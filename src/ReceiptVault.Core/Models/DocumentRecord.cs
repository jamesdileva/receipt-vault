namespace ReceiptVault.Core.Models;

/// <summary>
/// One filed vault document. Mirrors the <c>documents</c> table (docs/architecture-suite/03-data-model.md).
/// Files themselves live on disk; only metadata + extracted text live here.
/// </summary>
public sealed class DocumentRecord
{
    public long Id { get; set; }
    public string FileHash { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public string Vendor { get; set; } = string.Empty;
    public DateOnly PurchaseDate { get; set; }
    public decimal? TotalAmount { get; set; }
    public string Currency { get; set; } = "USD";
    public string? Category { get; set; }
    public string? DocType { get; set; }
    public DateOnly? WarrantyExpires { get; set; }
    public DateOnly? ReturnExpires { get; set; }
    public string? ItemsSummary { get; set; }
    public string RawOcrText { get; set; } = string.Empty;
    public bool NeedsReview { get; set; } = true;
    public string SourceType { get; set; } = "file";
    public string? EmailMessageId { get; set; }
    public string? EmailSubject { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Short label for lists.</summary>
    public string DisplayText =>
        $"{PurchaseDate:yyyy-MM-dd}  {Vendor}" +
        (TotalAmount is { } t ? $"  {t:0.00} {Currency}" : string.Empty) +
        (string.IsNullOrWhiteSpace(ItemsSummary) ? string.Empty : $"  —  {ItemsSummary}");
}
