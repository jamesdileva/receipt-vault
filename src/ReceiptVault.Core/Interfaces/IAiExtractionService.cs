using ReceiptVault.Core.Models;

namespace ReceiptVault.Core.Interfaces;

/// <summary>
/// Local-LLM field extraction. Implemented by the Ollama client in ReceiptVault.Ai.
/// Returns <c>null</c> when the LLM is unreachable or returns unusable output —
/// callers queue for retry; regex extraction already filed the document.
/// </summary>
public interface IAiExtractionService
{
    Task<AiExtractionResult?> TryExtractAsync(string promptText, CancellationToken cancellationToken = default);
}
