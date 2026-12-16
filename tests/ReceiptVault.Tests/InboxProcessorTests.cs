using Microsoft.Extensions.Logging.Abstractions;
using ReceiptVault.Core.Models;
using ReceiptVault.Extraction;
using ReceiptVault.Ingestion;

namespace ReceiptVault.Tests;

public sealed class InboxProcessorTests
{
    private const string ReceiptText = """
        ACME PARTS STORE
        2026-12-15
        Thermal Paste Tube 12.99
        Subtotal $30.00
        Total: $42.50
        """;

    private sealed class Fixture(TestVault vault) : IDisposable
    {
        public InboxProcessor Processor = new(
            vault.Paths,
            vault.Store,
            new TextExtractionService(NullLogger<TextExtractionService>.Instance),
            NullLogger<InboxProcessor>.Instance);

        public TestVault Vault { get; } = vault;

        public string Drop(string fileName, string contents)
        {
            var path = Path.Combine(Vault.Paths.InboxDir, fileName);
            File.WriteAllText(path, contents);
            return path;
        }

        public void Dispose() => Processor.Dispose();
    }

    private static Fixture NewFixture() => new(new TestVault());

    [Fact]
    public async Task Process_TxtReceipt_FilesRenamedIndexedAndSearchable()
    {
        using var fx = NewFixture();
        var source = fx.Drop("scan.txt", ReceiptText);

        var result = await fx.Processor.ProcessAsync(source);

        Assert.Equal(IngestionStatus.Filed, result.Status);
        Assert.NotNull(result.Document);
        var doc = result.Document!;
        Assert.Equal("ACME PARTS STORE", doc.Vendor);
        Assert.Equal(42.50m, doc.TotalAmount);
        Assert.False(File.Exists(source), "inbox file should have been moved");

        var archived = fx.Vault.Paths.AbsolutePath(doc.RelativePath);
        Assert.True(File.Exists(archived), $"archived file missing: {archived}");
        Assert.StartsWith("2026-12-15_", Path.GetFileName(archived));
        Assert.EndsWith("_42.50.txt", Path.GetFileName(archived));

        Assert.Single(fx.Vault.Store.Search("thermal paste"));
        Assert.Equal(1, fx.Vault.Store.Count());
    }

    [Fact]
    public async Task Process_SameFileTwice_SecondDropIsDuplicate()
    {
        using var fx = NewFixture();
        var first = fx.Drop("first.txt", ReceiptText);
        Assert.Equal(IngestionStatus.Filed, (await fx.Processor.ProcessAsync(first)).Status);

        var second = fx.Drop("copy-again.txt", ReceiptText);
        var duplicate = await fx.Processor.ProcessAsync(second);

        Assert.Equal(IngestionStatus.Duplicate, duplicate.Status);
        Assert.Equal(1, fx.Vault.Store.Count());
    }

    [Fact]
    public async Task Process_LockedPdf_WaitsForReleaseThenFiles()
    {
        using var fx = NewFixture();
        var pdfPath = Path.Combine(fx.Vault.Paths.InboxDir, "invoice.pdf");
        await File.WriteAllBytesAsync(pdfPath, SyntheticPdf.Build("Acme Parts Total 42.50"));

        // Simulate Chrome still writing the file: exclusive lock, released after ~900 ms.
        var lockStream = new FileStream(pdfPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var release = Task.Run(async () =>
        {
            await Task.Delay(900);
            lockStream.Dispose();
        });

        try
        {
            var result = await fx.Processor.ProcessAsync(pdfPath);
            Assert.Equal(IngestionStatus.Filed, result.Status);
            Assert.Contains("Acme", result.Document!.RawOcrText, StringComparison.OrdinalIgnoreCase);
        }
        finally { await release; }
    }

    [Fact]
    public async Task Process_EmptyFile_QuarantinedToFailed()
    {
        using var fx = NewFixture();
        var source = fx.Drop("empty.txt", string.Empty);

        var result = await fx.Processor.ProcessAsync(source);

        Assert.Equal(IngestionStatus.Failed, result.Status);
        Assert.False(File.Exists(source));
        Assert.Single(Directory.EnumerateFiles(fx.Vault.Paths.FailedDir));
        Assert.Equal(0, fx.Vault.Store.Count());
    }
}
