namespace ReceiptVault.Core.Models;

/// <summary>Fields deterministically extracted from raw receipt text (Sprint 1: regex only; Sprint 2 adds LLM).</summary>
public sealed record ExtractedFields(
    string Vendor,
    DateOnly? PurchaseDate,
    decimal? TotalAmount,
    string Currency,
    string? ItemsSummary);
