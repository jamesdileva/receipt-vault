using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;
using ReceiptVault.Email;
using ReceiptVault.Extraction;
using ReceiptVault.Ingestion;

namespace ReceiptVault.Tests;

public sealed class EmailTests
{
    private sealed class FakeRenderer(byte[]? pdfBytes) : IHtmlPdfRenderer
    {
        public string? LastHtml { get; private set; }

        public Task<byte[]?> RenderHtmlToPdfAsync(string html, CancellationToken cancellationToken = default)
        {
            LastHtml = html;
            return Task.FromResult(pdfBytes);
        }
    }

    private static string WriteEml(
        string dir,
        string fileName,
        string messageId,
        string subject,
        string? html,
        byte[]? pdfAttachment = null)
    {
        var message = new MimeMessage
        {
            From = { new MailboxAddress("Acme Store", "receipts@acme.example") },
            To = { new MailboxAddress("Me", "me@example.com") },
            Subject = subject,
            MessageId = messageId,
            Date = new DateTimeOffset(2026, 12, 15, 10, 30, 0, TimeSpan.Zero),
        };

        var builder = new BodyBuilder
        {
            HtmlBody = html,
            TextBody = "Plain text fallback",
        };
        if (pdfAttachment is not null)
            builder.Attachments.Add("invoice.pdf", pdfAttachment, new MimeKit.ContentType("application", "pdf"));
        message.Body = builder.ToMessageBody();

        var path = Path.Combine(dir, fileName);
        using var stream = File.Create(path);
        message.WriteTo(stream);
        return path;
    }

    // ── Parser ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Parser_ExtractsHeadersBodyAndAttachment()
    {
        var dir = Directory.CreateTempSubdirectory("ReceiptVaultEml-").FullName;
        try
        {
            var pdf = SyntheticPdf.Build("Acme Total 42.50");
            var path = WriteEml(dir, "mail.eml", "abc123@acme.example", "Your receipt",
                "<p>Total <b>$42.50</b></p>", pdf);

            var parsed = await new EmlParser().ParseAsync(path);

            Assert.Equal("abc123@acme.example", parsed.MessageId);
            Assert.Equal("Your receipt", parsed.Subject);
            Assert.Equal("receipts@acme.example", parsed.FromAddress);
            Assert.Equal(new DateOnly(2026, 12, 15), parsed.ReceivedDate);
            Assert.Contains("42.50", parsed.HtmlBody);
            var attachment = Assert.Single(parsed.Attachments);
            Assert.Equal("invoice.pdf", attachment.FileName);
            Assert.Equal(pdf, attachment.Data);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ── Attachment filter ──────────────────────────────────────────────────

    private static EmailAttachmentData Attachment(string name, int bytes, string? disposition = "attachment", string? contentId = null) =>
        new(name, "application/octet-stream", contentId, disposition, new byte[bytes]);

    [Fact]
    public void Filter_PdfAttachmentQualifies_LogoAndExeAndOversizeDoNot()
    {
        Assert.True(EmailAttachmentFilter.IsQualifying(Attachment("invoice.pdf", 50_000)));
        Assert.True(EmailAttachmentFilter.IsQualifying(Attachment("photo.jpg", 30_000, disposition: "inline")));
        Assert.False(EmailAttachmentFilter.IsQualifying(Attachment("logo.png", 5_000, disposition: "inline")));
        Assert.False(EmailAttachmentFilter.IsQualifying(Attachment("logo.png", 40_000, disposition: "inline", contentId: "logo1")));
        Assert.False(EmailAttachmentFilter.IsQualifying(Attachment("setup.exe", 100_000)));
        Assert.False(EmailAttachmentFilter.IsQualifying(Attachment("big.pdf", EmailAttachmentFilter.MaxAttachmentBytes + 1)));
    }

    // ── HTML cleaning ──────────────────────────────────────────────────────

    [Fact]
    public void HtmlCleaner_StripsScriptStyleAndTrackers_KeepsReceiptText()
    {
        const string html = """
            <html><head><style>body{color:red}</style><script>alert(1)</script></head>
            <body><p>ACME PARTS STORE</p><p>Total: $42.50</p>
            <img src="https://track.example/pixel.gif" width="1" height="1"></body></html>
            """;

        var text = HtmlEmailTextExtractor.ExtractCleanText(html, null);
        Assert.Contains("ACME PARTS STORE", text);
        Assert.Contains("42.50", text);
        Assert.DoesNotContain("alert(1)", text);
        Assert.DoesNotContain("color:red", text);

        var rendered = HtmlEmailTextExtractor.SanitizeHtmlForRender(html);
        Assert.DoesNotContain("track.example", rendered);
        Assert.DoesNotContain("alert(1)", rendered);
        Assert.Contains("42.50", rendered);
    }

    [Fact]
    public void HtmlCleaner_ForwardedChain_KeepsMerchantOriginalOnly()
    {
        const string forwarded = """
            From: me@example.com
            Sent: Monday
            ---------- Forwarded message ---------
            From: receipts@acme.example
            Subject: Your receipt
            Total: $42.50
            """;

        var cleaned = HtmlEmailTextExtractor.StripForwarded(forwarded);

        Assert.Contains("receipts@acme.example", cleaned);
        Assert.Contains("42.50", cleaned);
        Assert.DoesNotContain("me@example.com", cleaned);
    }

    // ── End-to-end ingestion ───────────────────────────────────────────────

    private sealed class Fixture(TestVault vault, FakeRenderer renderer) : IDisposable
    {
        public InboxProcessor Processor { get; } = new(
            vault.Paths,
            vault.Store,
            new TextExtractionService(NullLogger<TextExtractionService>.Instance),
            NullLogger<InboxProcessor>.Instance,
            enrichment: null,
            email: new EmailIngestionService(
                vault.Store, vault.Paths, renderer, NullLogger<EmailIngestionService>.Instance));

        public void Dispose() => Processor.Dispose();
    }

    [Fact]
    public async Task Ingest_EmlWithPdfAttachment_FilesWithProvenanceAndDedupes()
    {
        using var vault = new TestVault();
        using var fx = new Fixture(vault, new FakeRenderer(null));
        var pdf = SyntheticPdf.Build("Acme Parts Store Total $42.50");
        var eml = WriteEml(vault.Paths.InboxDir, "receipt.eml", "attach1@acme.example",
            "Your Acme receipt", "<p>see attachment</p>", pdf);

        var result = await fx.Processor.ProcessAsync(eml);

        Assert.Equal(IngestionStatus.Filed, result.Status);
        var doc = vault.Store.GetByEmailMessageId("attach1@acme.example");
        Assert.NotNull(doc);
        Assert.Equal("eml", doc!.SourceType);
        Assert.Equal("Your Acme receipt", doc.EmailSubject);
        Assert.True(File.Exists(vault.Paths.AbsolutePath(doc.RelativePath)));
        Assert.False(File.Exists(eml), "consumed .eml should be removed from Inbox");

        // Same email again (different file name): Message-ID dedupe, no second document.
        var copy = WriteEml(vault.Paths.InboxDir, "receipt-copy.eml", "attach1@acme.example",
            "Your Acme receipt", "<p>see attachment</p>", pdf);
        var duplicate = await fx.Processor.ProcessAsync(copy);

        Assert.Equal(IngestionStatus.Duplicate, duplicate.Status);
        Assert.Equal(1, vault.Store.Count());
        Assert.False(File.Exists(copy), "duplicate .eml copy should be removed from Inbox");
    }

    [Fact]
    public async Task Ingest_HtmlOnlyEmail_RendersPdfAndFilesIt()
    {
        using var vault = new TestVault();
        var renderer = new FakeRenderer(SyntheticPdf.Build("Acme Parts Store Total $42.50"));
        using var fx = new Fixture(vault, renderer);
        var eml = WriteEml(vault.Paths.InboxDir, "html-receipt.eml", "html1@acme.example",
            "Your Acme receipt",
            """
            <html><body><p>ACME PARTS STORE</p><p>Total: $42.50</p>
            <img src="https://track.example/pixel.gif"></body></html>
            """);

        var result = await fx.Processor.ProcessAsync(eml);

        Assert.Equal(IngestionStatus.Filed, result.Status);
        Assert.NotNull(result.Document);
        Assert.EndsWith(".pdf", result.Document!.RelativePath);
        Assert.Contains("42.50", result.Document.RawOcrText);
        Assert.Equal("eml", result.Document.SourceType);

        // The renderer only ever saw sanitized HTML (tracker pixel stripped).
        Assert.NotNull(renderer.LastHtml);
        Assert.DoesNotContain("track.example", renderer.LastHtml);
    }
}
