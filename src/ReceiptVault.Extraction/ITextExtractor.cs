namespace ReceiptVault.Extraction;

/// <summary>One concrete text extractor (PDF native text, Windows OCR, plain text).</summary>
internal interface ITextExtractor
{
    string Method { get; }
    bool CanHandle(string extension);
    Task<string> ExtractAsync(string path, CancellationToken cancellationToken = default);
}
