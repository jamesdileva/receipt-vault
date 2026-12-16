using ReceiptVault.Core.Models;

namespace ReceiptVault.Core.Services;

/// <summary>
/// Deterministic-before-clever merge (Sprint 2): LLM output is cross-checked against the
/// regex-extracted fields already on the document. Regex wins on any total/date disagreement —
/// the mismatch is flagged for the Review Card instead of silently trusting the LLM.
/// LLM-only values (no regex counterpart) are accepted but flagged <c>*_unverified</c>.
/// </summary>
public static class EnrichmentMerger
{
    public static readonly string[] Categories =
    [
        "Hardware", "Software/Subscription", "Utilities", "Groceries", "Medical", "Auto", "Other",
    ];

    public static readonly string[] DocTypes = ["receipt", "subscription", "warranty"];
    public static readonly string[] BillingCycles = ["Monthly", "Quarterly", "Yearly"];

    public const string FlagTotalMismatch = "total_mismatch";
    public const string FlagDateMismatch = "date_mismatch";
    public const string FlagTotalUnverified = "total_unverified";
    public const string FlagDateUnverified = "date_unverified";

    public static DocumentFieldUpdate Merge(DocumentRecord current, AiExtractionResult ai)
    {
        var existingFlags = SplitFlags(current.ReviewFlags);
        var flags = new List<string>();

        var (total, currency) = MergeTotal(current, ai, existingFlags, flags);
        var date = MergeDate(current, ai, existingFlags, flags);

        var category = Normalize(ai.Category, Categories) ?? current.Category ?? "Other";
        var docType = Normalize(ai.DocType, DocTypes) ?? current.DocType ?? "receipt";
        var (warrantyExpires, returnExpires) = ComputeDeadlines(date, category, docType, ai.WarrantyMonths);

        return new DocumentFieldUpdate(
            Vendor: FirstNonEmpty(ai.Vendor) ?? current.Vendor,
            PurchaseDate: date,
            TotalAmount: total,
            Currency: currency,
            Category: category,
            DocType: docType,
            BillingCycle: Normalize(ai.BillingCycle, BillingCycles) ?? current.BillingCycle,
            WarrantyExpires: warrantyExpires,
            ReturnExpires: returnExpires,
            ItemsSummary: FirstNonEmpty(ai.ItemsSummary) ?? current.ItemsSummary,
            NeedsReview: true,
            ReviewFlags: flags.Count > 0 ? string.Join(";", flags) : null);
    }

    /// <summary>
    /// Return deadline + warranty expiry. Return: +30 days for non-subscription documents.
    /// Warranty: explicit LLM months win; otherwise Hardware/warranty docs default to +12 months.
    /// </summary>
    public static (DateOnly? WarrantyExpires, DateOnly? ReturnExpires) ComputeDeadlines(
        DateOnly purchaseDate, string? category, string? docType, int? warrantyMonths)
    {
        DateOnly? returnExpires = docType == "subscription" ? null : purchaseDate.AddDays(30);
        DateOnly? warrantyExpires = null;
        if (warrantyMonths is > 0)
            warrantyExpires = purchaseDate.AddMonths(warrantyMonths.Value);
        else if (category == "Hardware" || docType == "warranty")
            warrantyExpires = purchaseDate.AddMonths(12);
        return (warrantyExpires, returnExpires);
    }

    private static (decimal? Total, string Currency) MergeTotal(
        DocumentRecord current, AiExtractionResult ai, string[] existingFlags, List<string> flags)
    {
        if (ai.TotalAmount is not { } aiTotal) return (current.TotalAmount, current.Currency);

        var hasRegexTotal = current.TotalAmount.HasValue && !existingFlags.Contains("total_missing");
        if (!hasRegexTotal)
        {
            flags.Add(FlagTotalUnverified);
            return (aiTotal, FirstNonEmpty(ai.Currency)?.ToUpperInvariant() ?? current.Currency);
        }

        if (Math.Abs(aiTotal - current.TotalAmount!.Value) > 0.01m)
            flags.Add(FlagTotalMismatch);

        // Regex value (and its currency) always wins.
        return (current.TotalAmount, current.Currency);
    }

    private static DateOnly MergeDate(
        DocumentRecord current, AiExtractionResult ai, string[] existingFlags, List<string> flags)
    {
        if (ai.PurchaseDate is not { } aiDate) return current.PurchaseDate;

        var hasRegexDate = current.PurchaseDate != default && !existingFlags.Contains("date_missing");
        if (!hasRegexDate)
        {
            flags.Add(FlagDateUnverified);
            return aiDate;
        }

        if (aiDate != current.PurchaseDate)
            flags.Add(FlagDateMismatch);

        return current.PurchaseDate;
    }

    public static string? Normalize(string? value, string[] allowed)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return allowed.FirstOrDefault(a => a.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public static string[] SplitFlags(string? flags) =>
        string.IsNullOrWhiteSpace(flags)
            ? []
            : flags.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string? FirstNonEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
