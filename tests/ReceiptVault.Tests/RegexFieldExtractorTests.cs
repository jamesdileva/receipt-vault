using ReceiptVault.Core.Services;

namespace ReceiptVault.Tests;

public sealed class RegexFieldExtractorTests
{
    private const string SyntheticReceipt = """
        ACME PARTS STORE
        Invoice Date: 12/15/2026
        Thermal Paste Tube 12.99
        Subtotal $30.00
        Tax $2.50
        Total: $42.50
        Thank you for shopping
        """;

    [Fact]
    public void Extract_VendorDateTotalCurrencySummary()
    {
        var fields = RegexFieldExtractor.Extract(SyntheticReceipt);

        Assert.Equal("ACME PARTS STORE", fields.Vendor);
        Assert.Equal(new DateOnly(2026, 12, 15), fields.PurchaseDate);
        Assert.Equal(42.50m, fields.TotalAmount); // not the $30.00 subtotal
        Assert.Equal("USD", fields.Currency);
        Assert.Contains("Thermal Paste", fields.ItemsSummary);
    }

    [Fact]
    public void Extract_GrandTotalBeatsPlainTotalAndIsoDateWins()
    {
        const string text = """
            ExampleSoft
            2026-01-03
            Pro License 199.00
            Total $199.00
            Grand Total: $210.50
            """;

        var fields = RegexFieldExtractor.Extract(text);

        Assert.Equal(new DateOnly(2026, 1, 3), fields.PurchaseDate);
        Assert.Equal(210.50m, fields.TotalAmount);
    }

    [Fact]
    public void Extract_WrittenDateAndAmountDue()
    {
        const string text = """
            City Utilities
            15 December 2026
            Electric Service 88.10
            Amount Due: 88.10
            """;

        var fields = RegexFieldExtractor.Extract(text);

        Assert.Equal(new DateOnly(2026, 12, 15), fields.PurchaseDate);
        Assert.Equal(88.10m, fields.TotalAmount);
    }

    [Fact]
    public void Extract_ConcatenatedRenderedText_StillFindsTotal()
    {
        // WebView2/Chromium PDFs can collapse lines: "...42.50Total: $42.50" (no word boundary).
        var fields = RegexFieldExtractor.Extract("HTMLMART STOREPremium Widget 42.50Total: $42.50");

        Assert.Equal(42.50m, fields.TotalAmount);
    }

    [Fact]
    public void Extract_EmptyText_DoesNotThrow()
    {
        var fields = RegexFieldExtractor.Extract(string.Empty);
        Assert.Equal("Unknown Vendor", fields.Vendor);
        Assert.Null(fields.TotalAmount);
    }
}
