using ReceiptVault.Core.Models;
using ReceiptVault.Core.Services;

namespace ReceiptVault.Tests;

public sealed class RecurrenceTests
{
    private static DocumentRecord Doc(string vendor, DateOnly date, string docType = "subscription",
        string category = "Software/Subscription", string? cycle = "Monthly") => new()
    {
        Vendor = vendor,
        PurchaseDate = date,
        TotalAmount = 12.99m,
        Currency = "USD",
        Category = category,
        DocType = docType,
        BillingCycle = cycle,
    };

    private static RecurringItem Item(string title, string? vendor, DateOnly nextDue,
        int cadence = 30, string kind = RecurringItem.KindSubscription) => new()
    {
        Title = title,
        Vendor = vendor,
        Kind = kind,
        Amount = 11.99m,
        CadenceDays = cadence,
        NextDueDate = nextDue,
        AutoRenew = true,
    };

    [Fact]
    public void Cadence_Mapping()
    {
        Assert.Equal(30, RecurrenceMath.CadenceDaysForCycle("Monthly"));
        Assert.Equal(90, RecurrenceMath.CadenceDaysForCycle("Quarterly"));
        Assert.Equal(365, RecurrenceMath.CadenceDaysForCycle("Yearly"));
        Assert.Equal(30, RecurrenceMath.CadenceDaysForCycle(null));
    }

    [Fact]
    public void Advance_PaidOnDueDate_MovesOneCycle()
    {
        var next = RecurrenceMath.AdvanceNextDue(new DateOnly(2026, 2, 14), 30, new DateOnly(2026, 2, 14));
        Assert.Equal(new DateOnly(2026, 3, 16), next);
    }

    [Fact]
    public void Advance_PaidEarly_SettlesUpcomingCycle()
    {
        var next = RecurrenceMath.AdvanceNextDue(new DateOnly(2026, 2, 14), 30, new DateOnly(2026, 2, 9));
        Assert.Equal(new DateOnly(2026, 3, 16), next); // scheduled + 30, not paid + 30
    }

    [Fact]
    public void Advance_PaidVeryLate_SkipsMissedCycles()
    {
        var next = RecurrenceMath.AdvanceNextDue(new DateOnly(2026, 1, 1), 30, new DateOnly(2026, 2, 15));
        Assert.Equal(new DateOnly(2026, 3, 2), next);
    }

    [Fact]
    public void Matcher_VendorFuzzyMatch_ChoosesClosestDue()
    {
        var items = new[]
        {
            Item("Spotify (old)", "Spotify", new DateOnly(2026, 1, 1)),          // overdue 45d
            Item("Spotify", "Spotify USA", new DateOnly(2026, 2, 15)),          // due tomorrow
            Item("Spotify chore?", "Spotify", new DateOnly(2026, 2, 14), kind: RecurringItem.KindChore),
        };

        var match = RecurringMatcher.FindMatch(items, Doc("Spotify", new DateOnly(2026, 2, 14)));

        Assert.NotNull(match);
        Assert.Equal("Spotify", match!.Title);
    }

    [Fact]
    public void Matcher_TooEarlyForCycle_NoMatch()
    {
        var items = new[] { Item("Spotify", "Spotify", new DateOnly(2026, 6, 1)) };
        Assert.Null(RecurringMatcher.FindMatch(items, Doc("Spotify", new DateOnly(2026, 2, 14))));
    }

    [Fact]
    public void Matcher_DifferentVendor_NoMatch()
    {
        var items = new[] { Item("Netflix", "Netflix", new DateOnly(2026, 2, 14)) };
        Assert.Null(RecurringMatcher.FindMatch(items, Doc("Spotify", new DateOnly(2026, 2, 14))));
    }

    [Fact]
    public void IsRecurringDocument_SubscriptionsAndUtilitiesOnly()
    {
        Assert.True(RecurringMatcher.IsRecurringDocument(Doc("Spotify", new DateOnly(2026, 2, 14))));
        Assert.True(RecurringMatcher.IsRecurringDocument(
            Doc("City Power", new DateOnly(2026, 2, 14), docType: "receipt", category: "Utilities", cycle: null)));
        Assert.False(RecurringMatcher.IsRecurringDocument(
            Doc("Amazon", new DateOnly(2026, 2, 14), docType: "receipt", category: "Hardware", cycle: null)));
    }
}
