namespace ReceiptVault.Extraction;

/// <summary>Plain .txt receipts (also handy for synthetic test fixtures).</summary>
internal sealed class PlainTextExtractor : ITextExtractor
{
    public string Method => "text";
    public bool CanHandle(string extension) => extension.Equals(".txt", StringComparison.OrdinalIgnoreCase);

    public Task<string> ExtractAsync(string path, CancellationToken cancellationToken = default) =>
        File.ReadAllTextAsync(path, cancellationToken);
}
