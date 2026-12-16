namespace ReceiptVault.Core.Models;

public enum IngestionStatus
{
    Filed,
    Duplicate,
    Failed,
}

/// <summary>Outcome of processing one inbox file. <see cref="Document"/> is set only when filed.</summary>
public sealed record IngestionResult(
    IngestionStatus Status,
    string SourcePath,
    string Message,
    DocumentRecord? Document = null);
