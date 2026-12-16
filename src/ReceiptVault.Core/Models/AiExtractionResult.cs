namespace ReceiptVault.Core.Models;

/// <summary>
/// Structured fields from the local LLM (Sprint 2). Every field is optional —
/// the merger cross-checks these against deterministic regex extraction before anything is trusted.
/// </summary>
public sealed record AiExtractionResult(
    string? Vendor,
    DateOnly? PurchaseDate,
    decimal? TotalAmount,
    string? Currency,
    string? Category,
    string? DocType,
    string? BillingCycle,
    int? WarrantyMonths,
    string? ItemsSummary);
