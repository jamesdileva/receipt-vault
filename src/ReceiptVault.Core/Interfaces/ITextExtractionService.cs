using ReceiptVault.Core.Models;

namespace ReceiptVault.Core.Interfaces;

/// <summary>Turns a file (PDF/image/text) into raw text. Implemented in ReceiptVault.Extraction.</summary>
public interface ITextExtractionService
{
    bool Supports(string path);

    Task<TextExtractionResult> ExtractAsync(string path, CancellationToken cancellationToken = default);
}
