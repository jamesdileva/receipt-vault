namespace ReceiptVault.Core.Models;

/// <summary>Full set of editable document fields, applied by enrichment merge or a Review Card save.</summary>
public sealed record DocumentFieldUpdate(
    string Vendor,
    DateOnly PurchaseDate,
    decimal? TotalAmount,
    string Currency,
    string? Category,
    string? DocType,
    string? BillingCycle,
    DateOnly? WarrantyExpires,
    DateOnly? ReturnExpires,
    string? ItemsSummary,
    bool NeedsReview,
    string? ReviewFlags);
