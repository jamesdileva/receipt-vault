using Microsoft.Extensions.Logging;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;

namespace ReceiptVault.Extraction;

/// <summary>
/// Extraction order: native PDF text (PdfPig) → Windows OCR for images → plain text.
/// A failed/empty extractor falls through to the next candidate; nothing here throws
/// for a single bad file (the ingestion pipeline decides quarantine vs file).
/// </summary>
public sealed class TextExtractionService(ILogger<TextExtractionService> logger) : ITextExtractionService
{
    private readonly ITextExtractor[] _extractors =
    [
        new PdfTextExtractor(),
        new WindowsOcrExtractor(),
        new PlainTextExtractor(),
    ];

    public bool Supports(string path)
    {
        var ext = Path.GetExtension(path);
        return _extractors.Any(e => e.CanHandle(ext));
    }

    public async Task<TextExtractionResult> ExtractAsync(string path, CancellationToken cancellationToken = default)
    {
        var ext = Path.GetExtension(path);
        foreach (var extractor in _extractors.Where(e => e.CanHandle(ext)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var text = await extractor.ExtractAsync(path, cancellationToken);
                if (!string.IsNullOrWhiteSpace(text))
                    return new TextExtractionResult(text, extractor.Method);

                logger.LogDebug("{Method} produced no text for {File}; trying next extractor",
                    extractor.Method, Path.GetFileName(path));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "{Method} extraction failed for {File}",
                    extractor.Method, Path.GetFileName(path));
            }
        }

        return new TextExtractionResult(string.Empty, "none");
    }
}
