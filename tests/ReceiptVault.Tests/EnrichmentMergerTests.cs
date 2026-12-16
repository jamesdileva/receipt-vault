using ReceiptVault.Core.Models;
using ReceiptVault.Core.Services;

namespace ReceiptVault.Tests;

public sealed class EnrichmentMergerTests
{
    private static DocumentRecord RegexDoc() => new()
    {
        Id = 1,
        Vendor = "ACME PARTS",
        PurchaseDate = new DateOnly(2026, 12, 15),
        TotalAmount = 42.50m,
        Currency = "USD",
        Category = "Other",
        DocType = "receipt",
        ItemsSummary = "Thermal Paste Tube",
        RawOcrText = string.Empty,
        NeedsReview = true,
    };

    private static AiExtractionResult Ai(
        decimal? total = 42.50m, DateOnly? date = null, string category = "Hardware",
        string docType = "receipt", string? cycle = null, int? warrantyMonths = null) =>
        new("Acme Parts", date ?? new DateOnly(2026, 12, 15), total, "USD",
            category, docType, cycle, warrantyMonths, "Thermal Paste Tube");

    [Fact]
    public void Merge_Agreement_AppliesAiFieldsAndHardwareWarranty()
    {
        var merged = EnrichmentMerger.Merge(RegexDoc(), Ai(warrantyMonths: 24));

        Assert.Equal("Acme Parts", merged.Vendor);
        Assert.Equal(42.50m, merged.TotalAmount);
        Assert.Null(merged.ReviewFlags);
        Assert.Equal(new DateOnly(2028, 12, 15), merged.WarrantyExpires); // explicit 24 months
        Assert.Equal(new DateOnly(2027, 1, 14), merged.ReturnExpires);   // +30 days
        Assert.True(merged.NeedsReview);
    }

    [Fact]
    public void Merge_TotalMismatch_KeepsRegexTotalAndFlags()
    {
        var merged = EnrichmentMerger.Merge(RegexDoc(), Ai(total: 999.99m));

        Assert.Equal(42.50m, merged.TotalAmount);
        Assert.Contains("total_mismatch", merged.ReviewFlags);
    }

    [Fact]
    public void Merge_DateMismatch_KeepsRegexDateAndFlags()
    {
        var merged = EnrichmentMerger.Merge(RegexDoc(), Ai(date: new DateOnly(2020, 1, 1)));

        Assert.Equal(new DateOnly(2026, 12, 15), merged.PurchaseDate);
        Assert.Contains("date_mismatch", merged.ReviewFlags);
    }

    [Fact]
    public void Merge_NoRegexTotal_AcceptsLlmTotalAsUnverified()
    {
        var doc = RegexDoc();
        doc.TotalAmount = null;
        doc.ReviewFlags = "total_missing";

        var merged = EnrichmentMerger.Merge(doc, Ai(total: 55.00m));

        Assert.Equal(55.00m, merged.TotalAmount);
        Assert.Contains("total_unverified", merged.ReviewFlags);
    }

    [Fact]
    public void Merge_Subscription_NoReturnDeadlineAndCycleKept()
    {
        var merged = EnrichmentMerger.Merge(RegexDoc(),
            Ai(category: "Software/Subscription", docType: "subscription", cycle: "Monthly"));

        Assert.Null(merged.ReturnExpires);
        Assert.Equal("Monthly", merged.BillingCycle);
    }

    [Fact]
    public void Truncator_ShortTextUnchanged_LongTextKeepsHeadAndTail()
    {
        Assert.Equal("short", TextTruncator.ForLlm("short"));

        var longText =
            string.Join(string.Empty, Enumerable.Repeat("HEADMARKER ", 500)) +
            string.Join(string.Empty, Enumerable.Repeat("middle filler ", 500)) +
            string.Join(string.Empty, Enumerable.Repeat("TAILMARKER ", 200));
        var truncated = TextTruncator.ForLlm(longText);

        Assert.True(truncated.Length <= 3100, $"expected <=~3000 chars, got {truncated.Length}");
        Assert.Contains("HEADMARKER", truncated);
        Assert.Contains("TAILMARKER", truncated);
        Assert.Contains("middle truncated", truncated);
    }
}
