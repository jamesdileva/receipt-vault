using ReceiptVault.Core.Models;

namespace ReceiptVault.Core.Interfaces;

/// <summary>
/// Email-file ingestion (Sprint 4: dropped <c>.eml</c>). Extracted attachments / rendered
/// HTML PDFs are handed back to the caller as temp files in the Inbox, which runs them
/// through the standard pipeline via <paramref name="processExtractedFile"/> — the callback
/// runs inside the caller's ingestion gate, so implementations must not re-enter the pipeline.
/// Implemented in ReceiptVault.Email.
/// </summary>
public interface IEmailIngestionService
{
    bool SupportsEmail(string path);

    Task<EmailIngestionOutcome> IngestAsync(
        string path,
        Func<string, CancellationToken, Task<IngestionResult>> processExtractedFile,
        CancellationToken cancellationToken = default);
}
