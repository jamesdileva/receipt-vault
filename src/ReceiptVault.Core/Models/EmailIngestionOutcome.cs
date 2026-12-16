namespace ReceiptVault.Core.Models;

/// <summary>Outcome of ingesting one email file (may file 0..n documents).</summary>
public sealed record EmailIngestionOutcome(
    IngestionStatus Status,
    string Message,
    IReadOnlyList<DocumentRecord> FiledDocuments);
