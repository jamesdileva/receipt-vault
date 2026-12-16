using Microsoft.Extensions.Logging;
using ReceiptVault.Core;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;
using ReceiptVault.Core.Services;

namespace ReceiptVault.Email;

/// <summary>
/// Sprint 4 email pipeline for dropped <c>.eml</c> files (Tier 1 — zero credentials):
/// dedupe by Message-ID first, file qualifying PDF/image attachments through the standard
/// pipeline, otherwise archive the HTML body as a clean PDF (WebView2, tracking pixels
/// blocked) and file that, falling back to the cleaned plain text.
/// Extracted files are written under <c>Inbox\_email_tmp\</c> (the watcher doesn't recurse,
/// so no double-processing) and handed to <paramref name="processExtractedFile"/>.
/// </summary>
public sealed class EmailIngestionService(
    IDocumentStore store,
    VaultPaths paths,
    IHtmlPdfRenderer? renderer,
    ILogger<EmailIngestionService> logger) : IEmailIngestionService
{
    private readonly EmlParser _parser = new();

    public bool SupportsEmail(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".eml", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".msg", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<EmailIngestionOutcome> IngestAsync(
        string path,
        Func<string, CancellationToken, Task<IngestionResult>> processExtractedFile,
        CancellationToken cancellationToken = default)
    {
        if (Path.GetExtension(path).Equals(".msg", StringComparison.OrdinalIgnoreCase))
        {
            return new EmailIngestionOutcome(IngestionStatus.Failed,
                "Outlook .msg files aren't supported yet — in Outlook use File → Save As, choose .eml, then drop it in again.",
                []);
        }

        ParsedEmail parsed;
        try
        {
            parsed = await _parser.ParseAsync(path, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not parse email file {File}", Path.GetFileName(path));
            return new EmailIngestionOutcome(IngestionStatus.Failed, $"Could not parse email: {ex.Message}", []);
        }

        var messageId = !string.IsNullOrWhiteSpace(parsed.MessageId)
            ? parsed.MessageId!
            : "sha256:" + FileHasher.ComputeFileHash(path);

        if (store.EmailMessageExists(messageId))
        {
            logger.LogInformation("Duplicate email skipped (Message-ID already processed)");
            return new EmailIngestionOutcome(IngestionStatus.Duplicate,
                $"Duplicate email — already processed{(string.IsNullOrWhiteSpace(parsed.Subject) ? "" : $" (‘{parsed.Subject}’)")}.",
                []);
        }

        var filed = new List<DocumentRecord>();

        var qualifying = parsed.Attachments.Where(EmailAttachmentFilter.IsQualifying).ToArray();
        if (qualifying.Length > 0)
        {
            foreach (var attachment in qualifying)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await FileExtractedAsync(
                    attachment.Data, SafeFileName(attachment.FileName), processExtractedFile, cancellationToken);
                if (result is { Status: IngestionStatus.Filed, Document: { } doc })
                    filed.Add(doc);
                else
                    logger.LogWarning("Email attachment {Name} was not filed: {Message}",
                        attachment.FileName, result?.Message);
            }
        }
        else
        {
            await FileHtmlBodyAsync(parsed, filed, processExtractedFile, cancellationToken);
        }

        if (filed.Count == 0)
        {
            return new EmailIngestionOutcome(IngestionStatus.Failed,
                "Email contained no fileable receipt (no qualifying attachments and no readable body).",
                []);
        }

        // Provenance: first document carries the Message-ID (unique column);
        // sibling documents from the same email share subject + source only.
        for (var i = 0; i < filed.Count; i++)
        {
            var doc = filed[i];
            var stamp = i == 0 ? messageId : null;
            store.UpdateEmailProvenance(doc.Id, "eml", stamp, parsed.Subject);
            doc.SourceType = "eml";
            doc.EmailMessageId = stamp;
            doc.EmailSubject = parsed.Subject;
        }
        store.TryRecordEmailMessage(messageId, parsed.Subject, "eml", parsed.ReceivedDate);

        logger.LogInformation("Filed {Count} document(s) from email Message-ID {MessageId}", filed.Count, messageId);
        return new EmailIngestionOutcome(IngestionStatus.Filed,
            $"Email filed {filed.Count} document(s)" +
            (string.IsNullOrWhiteSpace(parsed.Subject) ? "." : $" — {parsed.Subject}"),
            filed);
    }

    private async Task FileHtmlBodyAsync(
        ParsedEmail parsed,
        List<DocumentRecord> filed,
        Func<string, CancellationToken, Task<IngestionResult>> processExtractedFile,
        CancellationToken cancellationToken)
    {
        var cleanedText = HtmlEmailTextExtractor.ExtractCleanText(parsed.HtmlBody, parsed.TextBody);
        if (string.IsNullOrWhiteSpace(cleanedText))
        {
            logger.LogDebug("HTML body produced no text and no attachments qualified");
            return;
        }

        // Preferred: visual PDF archive of the (sanitized) HTML body.
        byte[]? pdfBytes = null;
        if (renderer is not null)
        {
            try
            {
                pdfBytes = await renderer.RenderHtmlToPdfAsync(
                    HtmlEmailTextExtractor.SanitizeHtmlForRender(parsed.HtmlBody), cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "HTML→PDF rendering failed; falling back to text filing");
            }
        }

        if (pdfBytes is { Length: > 0 })
        {
            var baseName = Renamer.Sanitize(parsed.Subject, maxLength: 50);
            var pdfName = (string.IsNullOrWhiteSpace(baseName) ? "email-receipt" : baseName) + ".pdf";
            var result = await FileExtractedAsync(pdfBytes, pdfName, processExtractedFile, cancellationToken);
            if (result is { Status: IngestionStatus.Filed, Document: { } doc })
            {
                filed.Add(doc);
                return;
            }
            logger.LogDebug("Rendered PDF was not filed ({Message}); falling back to text", result?.Message);
        }

        // Fallback: file the cleaned plain text as its own document.
        var textResult = await FileExtractedAsync(
            System.Text.Encoding.UTF8.GetBytes(cleanedText), "email-body.txt", processExtractedFile, cancellationToken);
        if (textResult is { Status: IngestionStatus.Filed, Document: { } textDoc })
            filed.Add(textDoc);
    }

    private async Task<IngestionResult?> FileExtractedAsync(
        byte[] data,
        string fileName,
        Func<string, CancellationToken, Task<IngestionResult>> processExtractedFile,
        CancellationToken cancellationToken)
    {
        var tmpDir = Path.Combine(paths.InboxDir, "_email_tmp");
        Directory.CreateDirectory(tmpDir);
        var tempPath = Path.Combine(tmpDir, $"{Guid.NewGuid():N}-{fileName}");
        try
        {
            await File.WriteAllBytesAsync(tempPath, data, cancellationToken);
            return await processExtractedFile(tempPath, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed filing extracted email file {Name}", fileName);
            return null;
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); }
            catch (IOException) { /* filed files were moved out already; leftovers are harmless */ }
        }
    }

    private static string SafeFileName(string? fileName)
    {
        var name = string.IsNullOrWhiteSpace(fileName) ? "attachment" : Path.GetFileName(fileName);
        var sanitized = Renamer.Sanitize(Path.GetFileNameWithoutExtension(name), maxLength: 60);
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (sanitized.Length == 0) sanitized = "attachment";
        return sanitized + ext;
    }
}
