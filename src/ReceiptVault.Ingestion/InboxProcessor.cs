using Microsoft.Extensions.Logging;
using ReceiptVault.Core;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;
using ReceiptVault.Core.Services;

namespace ReceiptVault.Ingestion;

/// <summary>
/// The ingestion pipeline for one inbox file: exclusive-read retry → SHA-256 dedupe →
/// text extraction → regex fields → clean rename into <c>YYYY\MM\</c> → SQLite + FTS5.
/// One bad file never blocks the rest: failures are quarantined to <c>Inbox\_failed\</c>.
/// Serialised internally so concurrent watcher events can't race the DB or file moves.
/// (LLM enrichment + Review Card land in Sprint 2; email in Sprints 4–5.)
/// </summary>
public sealed class InboxProcessor(
    VaultPaths paths,
    IDocumentStore store,
    ITextExtractionService extraction,
    ILogger<InboxProcessor> logger,
    EnrichmentProcessor? enrichment = null,
    IEmailIngestionService? email = null) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool IsSupported(string path) =>
        extraction.Supports(path) || (email?.SupportsEmail(path) ?? false);

    public async Task<IngestionResult> ProcessAsync(string path, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await ProcessCoreAsync(path, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IngestionResult> ProcessCoreAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
            return new IngestionResult(IngestionStatus.Failed, path, "File no longer exists.");

        if (!IsSupported(path))
            return new IngestionResult(IngestionStatus.Failed, path, $"Unsupported file type: {Path.GetExtension(path)}");

        // Browsers lock files mid-save: FileSystemWatcher fires before writing finishes.
        if (!await WaitForExclusiveReadAsync(path, cancellationToken))
        {
            logger.LogWarning("File still locked after retries, leaving in inbox: {File}", Path.GetFileName(path));
            return new IngestionResult(IngestionStatus.Failed, path, "File is locked by another process; will retry on next scan.");
        }

        // Sprint 4: emails branch off before hashing/filing — attachments and rendered
        // HTML PDFs re-enter ProcessCoreAsync through the callback (already inside the gate).
        if (email is not null && email.SupportsEmail(path))
            return await ProcessEmailAsync(path, cancellationToken);

        string hash;
        try { hash = FileHasher.ComputeFileHash(path); }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not hash {File}", Path.GetFileName(path));
            return new IngestionResult(IngestionStatus.Failed, path, "Could not read file for hashing.");
        }

        var existing = store.GetByHash(hash);
        if (existing is not null)
        {
            logger.LogInformation("Duplicate dropped: {File} already filed as {Path}", Path.GetFileName(path), existing.RelativePath);
            return new IngestionResult(IngestionStatus.Duplicate, path,
                $"Duplicate — already filed as {existing.RelativePath}");
        }

        var extracted = await extraction.ExtractAsync(path, cancellationToken);
        if (string.IsNullOrWhiteSpace(extracted.Text))
        {
            var dest = MoveToFailed(path);
            logger.LogWarning("No extractable text ({Method}); quarantined {File} to {Dest}",
                extracted.Method, Path.GetFileName(path), Path.GetFileName(dest));
            return new IngestionResult(IngestionStatus.Failed, path,
                $"No extractable text — moved to Inbox\\_failed\\{Path.GetFileName(dest)}");
        }

        var fields = RegexFieldExtractor.Extract(extracted.Text);
        var date = fields.PurchaseDate ?? DateOnly.FromDateTime(File.GetLastWriteTime(path));

        // Reliability markers for the enrichment merger: a missing regex date/total
        // means the stored value is a fallback (file date / null), not a regex match.
        var initialFlags = new List<string>();
        if (fields.PurchaseDate is null) initialFlags.Add("date_missing");
        if (fields.TotalAmount is null) initialFlags.Add("total_missing");

        // Sprint 6 double-charge guard: same Vendor+Date+Total as an existing document.
        // Near-identical receipt text = same receipt in another form → quarantine the copy.
        // Different line items = plausibly a separate purchase → file it, flagged for review.
        if (fields.PurchaseDate is not null && fields.TotalAmount is { } totalForGuard)
        {
            var candidates = store.GetByVendorDateTotal(fields.Vendor, date, totalForGuard);
            var sameReceipt = candidates.FirstOrDefault(c =>
                DuplicateHeuristic.IsSameReceiptText(c.RawOcrText, extracted.Text));
            if (sameReceipt is not null)
            {
                var dest = MoveToDuplicates(path);
                logger.LogWarning(
                    "Possible duplicate charge ({Vendor} {Date} {Total}); quarantined copy to {Dest}",
                    fields.Vendor, date, totalForGuard, Path.GetFileName(dest));
                return new IngestionResult(IngestionStatus.Duplicate, path,
                    $"Possible duplicate charge — same vendor/date/total and receipt text as {sameReceipt.RelativePath}; " +
                    $"copy moved to Inbox\\_duplicates\\{Path.GetFileName(dest)}");
            }
            if (candidates.Count > 0)
                initialFlags.Add("possible_duplicate");
        }
        var extension = Path.GetExtension(path);
        var fileName = Renamer.BuildFileName(date, fields.Vendor, fields.ItemsSummary, fields.TotalAmount, extension);

        var archiveDir = paths.ArchiveDir(date);
        Directory.CreateDirectory(archiveDir);
        var target = ResolveCollision(Path.Combine(archiveDir, fileName), extension);
        fileName = Path.GetFileName(target);

        var record = new DocumentRecord
        {
            FileHash = hash,
            RelativePath = VaultPaths.RelativeArchivePath(date, fileName),
            Vendor = fields.Vendor,
            PurchaseDate = date,
            TotalAmount = fields.TotalAmount,
            Currency = fields.Currency,
            Category = "Other",
            DocType = "receipt",
            // Default return window (+30 days); AI enrichment may refine deadlines in Sprint 2+.
            ReturnExpires = date.AddDays(30),
            ItemsSummary = fields.ItemsSummary,
            RawOcrText = extracted.Text,
            NeedsReview = true,
            ReviewFlags = initialFlags.Count > 0 ? string.Join(";", initialFlags) : null,
            SourceType = "file",
        };

        File.Move(path, target);
        try
        {
            store.Insert(record);
            store.EnqueueEnrichment(record.Id);
            enrichment?.TriggerBackgroundDrain();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "DB insert failed for {File}; moving it back to inbox", fileName);
            try { File.Move(target, path); } catch (IOException) { /* leave filed copy; surfaced below */ }
            return new IngestionResult(IngestionStatus.Failed, path, $"Database error: {ex.Message}");
        }

        logger.LogInformation("Filed {File} ({Method}, vendor={Vendor}, total={Total})",
            fileName, extracted.Method, record.Vendor, record.TotalAmount);
        return new IngestionResult(IngestionStatus.Filed, path, $"Filed as {record.RelativePath}", record);
    }

    private async Task<IngestionResult> ProcessEmailAsync(string path, CancellationToken cancellationToken)
    {
        var outcome = await email!.IngestAsync(
            path,
            (extractedPath, ct) => ProcessCoreAsync(extractedPath, ct),
            cancellationToken);

        switch (outcome.Status)
        {
            case IngestionStatus.Filed:
                TryDelete(path); // consumed: documents now live in the archive
                return new IngestionResult(IngestionStatus.Filed, path, outcome.Message,
                    outcome.FiledDocuments.FirstOrDefault());
            case IngestionStatus.Duplicate:
                TryDelete(path); // already in the vault; don't leave copies to re-scan forever
                return new IngestionResult(IngestionStatus.Duplicate, path, outcome.Message);
            default:
                try
                {
                    var dest = MoveToFailed(path);
                    return new IngestionResult(IngestionStatus.Failed, path,
                        outcome.Message + $" Moved to Inbox\\_failed\\{Path.GetFileName(dest)}");
                }
                catch (IOException)
                {
                    return new IngestionResult(IngestionStatus.Failed, path, outcome.Message);
                }
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { /* best effort; a leftover copy dedupes by Message-ID next time */ }
    }

    /// <summary>Retry until the file can be opened for reading (~5 s total), then give up.</summary>
    private static async Task<bool> WaitForExclusiveReadAsync(string path, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 25; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(200, cancellationToken);
            }
        }
        return false;
    }

    private string MoveToDuplicates(string path)
    {
        Directory.CreateDirectory(paths.DuplicatesDir);
        var dest = ResolveCollision(Path.Combine(paths.DuplicatesDir, Path.GetFileName(path)), Path.GetExtension(path));
        File.Move(path, dest);
        return dest;
    }

    private string MoveToFailed(string path)
    {
        Directory.CreateDirectory(paths.FailedDir);
        var dest = ResolveCollision(Path.Combine(paths.FailedDir, Path.GetFileName(path)), Path.GetExtension(path));
        File.Move(path, dest);
        return dest;
    }

    private static string ResolveCollision(string targetPath, string extension)
    {
        if (!File.Exists(targetPath)) return targetPath;
        var dir = Path.GetDirectoryName(targetPath)!;
        var stem = Path.GetFileNameWithoutExtension(targetPath);
        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{stem}-{i}{extension}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    public void Dispose() => _gate.Dispose();
}
