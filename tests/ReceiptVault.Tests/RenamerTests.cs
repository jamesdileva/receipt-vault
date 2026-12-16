using ReceiptVault.Core.Services;

namespace ReceiptVault.Tests;

public sealed class RenamerTests
{
    [Fact]
    public void BuildFileName_WithAmount_MatchesCanonFormat()
    {
        var name = Renamer.BuildFileName(
            new DateOnly(2026, 12, 15), "Amazon", "RTX 3060 Ti", 249.99m, ".PDF");

        Assert.Equal("2026-12-15_Amazon_RTX_3060_Ti_249.99.pdf", name);
    }

    [Fact]
    public void BuildFileName_WithoutAmount_OmitsAmountSegment()
    {
        var name = Renamer.BuildFileName(new DateOnly(2026, 12, 15), "Acme", "Widget", null, ".txt");

        Assert.Equal("2026-12-15_Acme_Widget.txt", name);
    }

    [Fact]
    public void BuildFileName_StripsInvalidFileNameCharsAndSpaces()
    {
        var name = Renamer.BuildFileName(
            new DateOnly(2026, 12, 15), "A/B:C*D?", "x y  z", 1.00m, "pdf");

        Assert.DoesNotContain(" ", name);
        Assert.DoesNotContain("/", name);
        Assert.DoesNotContain(":", name);
        Assert.EndsWith("1.00.pdf", name);
    }

    [Fact]
    public void Sanitize_TruncatesToMaxLength()
    {
        Assert.True(Renamer.Sanitize(new string('a', 200), maxLength: 40).Length <= 40);
    }
}
