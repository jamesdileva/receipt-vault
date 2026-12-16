using UglyToad.PdfPig;

namespace ReceiptVault.Extraction;

/// <summary>Native text layer of digital PDFs via PdfPig — no OCR needed when text is embedded.</summary>
internal sealed class PdfTextExtractor : ITextExtractor
{
    public string Method => "pdf";
    public bool CanHandle(string extension) => extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    public Task<string> ExtractAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var doc = PdfDocument.Open(path);
        var pages = new List<string>();
        foreach (var page in doc.GetPages())
        {
            cancellationToken.ThrowIfCancellationRequested();
            pages.Add(page.Text);
        }
        return Task.FromResult(string.Join("\n", pages));
    }
}
