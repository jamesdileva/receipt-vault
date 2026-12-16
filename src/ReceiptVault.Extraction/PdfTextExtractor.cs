using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace ReceiptVault.Extraction;

/// <summary>
/// Native text layer of digital PDFs via PdfPig — no OCR needed when text is embedded.
/// Lines are reconstructed from word bounding boxes: raw <c>Page.Text</c> on
/// Chromium/WebView2-rendered PDFs collapses lines ("...42.50Total: $42.50"), which
/// breaks downstream line-based regex extraction (found in the Sprint 4 smoke).
/// Falls back to <c>Page.Text</c> when no words are reported.
/// </summary>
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
            pages.Add(ExtractPageText(page));
        }
        // \f page separator: lets TextTruncator send Page 1 + last page to the LLM (Sprint 2).
        return Task.FromResult(string.Join("\f\n", pages));
    }

    private static string ExtractPageText(Page page)
    {
        try
        {
            var words = page.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)).ToList();
            if (words.Count == 0) return page.Text;

            // Group words into lines by baseline (BoundingBox.Bottom), top of page first
            // (PDF coordinates: larger Y is higher on the page).
            var lines = new List<(double Bottom, List<Word> Words)>();
            foreach (var word in words.OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left))
            {
                var box = word.BoundingBox;
                var tolerance = Math.Max(3.0, box.Height * 0.5);
                var line = lines.FirstOrDefault(l => Math.Abs(l.Bottom - box.Bottom) <= tolerance);
                if (line.Words is null)
                {
                    line = (box.Bottom, new List<Word>());
                    lines.Add(line);
                }
                line.Words.Add(word);
            }

            var text = string.Join("\n", lines
                .OrderByDescending(l => l.Bottom)
                .Select(l => string.Join(" ", l.Words
                    .OrderBy(w => w.BoundingBox.Left)
                    .Select(w => w.Text.Trim()))));

            return string.IsNullOrWhiteSpace(text) ? page.Text : text;
        }
        catch (Exception)
        {
            return page.Text;
        }
    }
}
