using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using ReceiptVault.Core.Models;
using ReceiptVault.Core.Services;
using ReceiptVault.Extraction;
using ReceiptVault.Ingestion;

namespace ReceiptVault.Tests;

public sealed class ExportTests
{
    private static DocumentRecord Doc(string hash, string vendor, DateOnly date, decimal total,
        string category, string summary) => new()
    {
        FileHash = hash,
        RelativePath = $@"{date:yyyy}\{date:MM}\{hash}.txt",
        Vendor = vendor,
        PurchaseDate = date,
        TotalAmount = total,
        Currency = "USD",
        Category = category,
        DocType = "receipt",
        ItemsSummary = summary,
        RawOcrText = "synthetic",
        NeedsReview = false,
    };

    [Fact]
    public void Csv_EscapesCommasAndQuotes()
    {
        var doc = Doc("h1", "Acme, Inc.", new DateOnly(2026, 12, 15), 42.50m, "Hardware", "Widget \"pro\"");
        var csv = ExportBuilder.BuildCsv([doc]);

        var lines = csv.TrimEnd().Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("id,vendor,purchase_date", lines[0]);
        Assert.Contains("\"Acme, Inc.\"", lines[1]);
        Assert.Contains("\"Widget \"\"pro\"\"\"", lines[1]);
        Assert.Contains("42.50", lines[1]);
    }

    [Fact]
    public void Export_RoundTrip_FilteredCsvAndZipWithMissingFile()
    {
        using var vault = new TestVault();

        var a = Doc("ha", "Acme", new DateOnly(2026, 1, 10), 10.00m, "Hardware", "Widget");
        var b = Doc("hb", "Beta", new DateOnly(2026, 6, 15), 20.00m, "Utilities", "Electric bill");
        var c = Doc("hc", "Acme", new DateOnly(2027, 2, 1), 30.00m, "Hardware", "Gadget");
        foreach (var doc in new[] { a, b, c })
        {
            vault.Store.Insert(doc);
            var absolute = vault.Paths.AbsolutePath(doc.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
            File.WriteAllBytes(absolute, Encoding.UTF8.GetBytes($"content-{doc.FileHash}"));
        }

        // Store filter: 2026 only, Hardware only → just doc A.
        var filtered = vault.Store.GetDocumentsForExport(
            new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), "Hardware");
        Assert.Single(filtered);
        Assert.Equal("ha", filtered[0].FileHash);

        // CSV round-trip shape: header + one row per document.
        var all = vault.Store.GetDocumentsForExport(null, null, null);
        var csv = ExportBuilder.BuildCsv(all);
        Assert.Equal(4, csv.TrimEnd().Split('\n').Length);

        // ZIP: delete one file → reported missing, others bundled + manifest present.
        File.Delete(vault.Paths.AbsolutePath(b.RelativePath));
        var zip = ExportBuilder.BuildZip(all, relativePath =>
        {
            var absolute = vault.Paths.AbsolutePath(relativePath);
            return File.Exists(absolute) ? File.ReadAllBytes(absolute) : null;
        });

        Assert.Equal(2, zip.IncludedFiles);
        Assert.Equal(1, zip.MissingFiles);

        using var archive = new ZipArchive(new MemoryStream(zip.ZipBytes), ZipArchiveMode.Read);
        var names = archive.Entries.Select(e => e.FullName).ToArray();
        Assert.Contains(ExportBuilder.ManifestFileName, names);
        Assert.Contains("2026/01/ha.txt", names);
        Assert.Contains("2027/02/hc.txt", names);
        Assert.DoesNotContain("2026/06/hb.txt", names);
    }

    [Fact]
    public void DuplicateHeuristic_SameTextHigh_DifferentItemsLow()
    {
        Assert.True(DuplicateHeuristic.IsSameReceiptText(
            "Acme Total $42.50 Thermal Paste", "acme total 42.50 thermal paste!!!"));
        Assert.False(DuplicateHeuristic.IsSameReceiptText(
            "Acme 2026-12-15 Thermal Paste Tube Total $42.50",
            "Acme 2026-12-15 Graphics Card Screws Total $42.50"));
        Assert.Equal(0, DuplicateHeuristic.Similarity("", "anything"));
    }

    [Fact]
    public void Handoff_CopiesWithCollisionSuffix_AndParsesArgs()
    {
        var dir = Directory.CreateTempSubdirectory("ReceiptVaultHandoff-").FullName;
        try
        {
            var inbox = Path.Combine(dir, "Inbox");
            var source = Path.Combine(dir, "crop.png");
            File.WriteAllBytes(source, [1, 2, 3]);

            var first = InboxHandoff.CopyToInbox(source, inbox);
            var second = InboxHandoff.CopyToInbox(source, inbox);

            Assert.True(File.Exists(first));
            Assert.True(File.Exists(second));
            Assert.NotEqual(first, second);
            Assert.Equal([1, 2, 3], File.ReadAllBytes(first));

            // Already in the inbox: returns itself, no error.
            Assert.Equal(first, InboxHandoff.CopyToInbox(first, inbox));

            Assert.Throws<FileNotFoundException>(
                () => InboxHandoff.CopyToInbox(Path.Combine(dir, "missing.png"), inbox));

            Assert.True(InboxHandoff.TryParseAddArgs(
                ["--add", "a.png", "--inbox", "X", "--add", "b.jpg"], "DEF", out var files, out var parsedInbox));
            Assert.Equal(["a.png", "b.jpg"], files);
            Assert.Equal("X", parsedInbox);
            Assert.False(InboxHandoff.TryParseAddArgs([], "DEF", out _, out _));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}

public sealed class DuplicateGuardTests
{
    private static InboxProcessor Processor(TestVault vault) => new(
        vault.Paths, vault.Store,
        new TextExtractionService(NullLogger<TextExtractionService>.Instance),
        NullLogger<InboxProcessor>.Instance);

    private static string Receipt(string itemLine) => """
        ACME PARTS STORE
        2026-12-15
        {ITEM}
        Total: $42.50
        """.Replace("{ITEM}", itemLine);

    [Fact]
    public async Task SameReceiptDifferentBytes_QuarantinedAsDuplicate()
    {
        using var vault = new TestVault();
        using var processor = Processor(vault);

        var firstPath = Path.Combine(vault.Paths.InboxDir, "first.txt");
        await File.WriteAllTextAsync(firstPath, Receipt("Thermal Paste Tube 12.99"));
        Assert.Equal(IngestionStatus.Filed, (await processor.ProcessAsync(firstPath)).Status);

        // Same receipt, different bytes (extra whitespace/case): hash differs, text matches.
        var secondPath = Path.Combine(vault.Paths.InboxDir, "screenshot.txt");
        await File.WriteAllTextAsync(secondPath,
            Receipt("thermal   paste tube 12.99").ToUpperInvariant());
        var result = await processor.ProcessAsync(secondPath);

        Assert.Equal(IngestionStatus.Duplicate, result.Status);
        Assert.Contains("Possible duplicate charge", result.Message);
        Assert.Equal(1, vault.Store.Count());
        Assert.False(File.Exists(secondPath));
        Assert.Single(Directory.EnumerateFiles(vault.Paths.DuplicatesDir));
    }

    [Fact]
    public async Task SameVendorDateTotalDifferentItems_FiledWithPossibleDuplicateFlag()
    {
        using var vault = new TestVault();
        using var processor = Processor(vault);

        var firstPath = Path.Combine(vault.Paths.InboxDir, "first.txt");
        await File.WriteAllTextAsync(firstPath, Receipt("Thermal Paste Tube 12.99"));
        Assert.Equal(IngestionStatus.Filed, (await processor.ProcessAsync(firstPath)).Status);

        var secondPath = Path.Combine(vault.Paths.InboxDir, "second.txt");
        await File.WriteAllTextAsync(secondPath, Receipt("RTX Graphics Card Bracket 42.50"));
        var result = await processor.ProcessAsync(secondPath);

        Assert.Equal(IngestionStatus.Filed, result.Status);
        Assert.Equal(2, vault.Store.Count());
        Assert.Contains("possible_duplicate", result.Document!.ReviewFlags);
    }
}
