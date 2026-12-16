using Microsoft.Extensions.Logging.Abstractions;
using ReceiptVault.Extraction;

namespace ReceiptVault.Tests;

public sealed class ExtractionTests
{
    private static TextExtractionService Service() =>
        new(NullLogger<TextExtractionService>.Instance);

    [Fact]
    public async Task Pdf_ExtractsNativeText()
    {
        var dir = Directory.CreateTempSubdirectory("ReceiptVaultPdf-").FullName;
        try
        {
            var path = Path.Combine(dir, "receipt.pdf");
            await File.WriteAllBytesAsync(path, SyntheticPdf.Build("Acme Parts Total 42.50"));

            var result = await Service().ExtractAsync(path);

            Assert.Equal("pdf", result.Method);
            Assert.Contains("Acme", result.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("42.50", result.Text);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public async Task Png_ExtractsTextViaWindowsOcr()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "ocr-receipt.png");
        Assert.True(File.Exists(path), $"OCR fixture missing: {path}");

        var result = await Service().ExtractAsync(path);

        Assert.Equal("ocr", result.Method);
        Assert.Contains("ACME", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("42", result.Text);
    }

    [Fact]
    public async Task Txt_ExtractsPlainText()
    {
        var dir = Directory.CreateTempSubdirectory("ReceiptVaultTxt-").FullName;
        try
        {
            var path = Path.Combine(dir, "receipt.txt");
            await File.WriteAllTextAsync(path, "Acme\nTotal 42.50");

            var result = await Service().ExtractAsync(path);

            Assert.Equal("text", result.Method);
            Assert.Contains("Acme", result.Text);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
