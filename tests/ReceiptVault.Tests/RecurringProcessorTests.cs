using Microsoft.Extensions.Logging.Abstractions;
using ReceiptVault.Core.Models;
using ReceiptVault.Ingestion;

namespace ReceiptVault.Tests;

public sealed class RecurringProcessorTests
{
    private static DocumentRecord SubscriptionDoc(TestVault vault, string hash, decimal total, DateOnly date)
    {
        var doc = new DocumentRecord
        {
            FileHash = hash,
            RelativePath = $@"2026\01\{hash}.txt",
            Vendor = "Spotify",
            PurchaseDate = date,
            TotalAmount = total,
            Currency = "USD",
            Category = "Software/Subscription",
            DocType = "subscription",
            BillingCycle = "Monthly",
            ItemsSummary = "Premium subscription",
            RawOcrText = "Spotify premium invoice",
            NeedsReview = true,
        };
        doc.Id = vault.Store.Insert(doc);
        return doc;
    }

    [Fact]
    public void Apply_FirstInvoice_CreatesItemSecondInvoiceFlagsPriceHike()
    {
        using var vault = new TestVault();
        var processor = new RecurringProcessor(vault.Store, NullLogger<RecurringProcessor>.Instance);

        var first = SubscriptionDoc(vault, "spot1", 11.99m, new DateOnly(2026, 1, 15));
        var created = processor.ApplyDocument(first)!;

        Assert.True(created.CreatedItem);
        var item = Assert.Single(vault.Store.GetAllRecurring());
        Assert.Equal("Spotify", item.Title);
        Assert.Equal(11.99m, item.Amount);
        Assert.Equal(new DateOnly(2026, 2, 14), item.NextDueDate);
        Assert.Single(vault.Store.GetPayments(item.Id));

        var second = SubscriptionDoc(vault, "spot2", 12.99m, new DateOnly(2026, 2, 14));
        var matched = processor.ApplyDocument(second)!;

        Assert.True(matched.MatchedPayment);
        Assert.True(matched.PriceChanged);
        Assert.Equal(11.99m, matched.PreviousAmount);
        Assert.Equal(12.99m, matched.NewAmount);

        var updated = vault.Store.GetRecurringById(item.Id)!;
        Assert.Equal(12.99m, updated.Amount);
        Assert.Equal(new DateOnly(2026, 3, 16), updated.NextDueDate);
        Assert.Equal(2, vault.Store.GetPayments(item.Id).Count);

        var flagged = vault.Store.GetById(second.Id)!;
        Assert.Contains("price_increase", flagged.ReviewFlags);
        Assert.True(flagged.NeedsReview);

        // Idempotent: applying the same invoice again changes nothing.
        Assert.Null(processor.ApplyDocument(second));
        Assert.Equal(2, vault.Store.GetPayments(item.Id).Count);
    }

    [Fact]
    public void Apply_OneOffReceipt_DoesNothing()
    {
        using var vault = new TestVault();
        var processor = new RecurringProcessor(vault.Store, NullLogger<RecurringProcessor>.Instance);
        var doc = vault.SampleDocument(); // Hardware-ish receipt, doc_type receipt
        doc.Id = vault.Store.Insert(doc);

        Assert.Null(processor.ApplyDocument(doc));
        Assert.Empty(vault.Store.GetAllRecurring());
    }

    [Fact]
    public void Complete_Chore_AdvancesDueDate()
    {
        using var vault = new TestVault();
        var processor = new RecurringProcessor(vault.Store, NullLogger<RecurringProcessor>.Instance);
        var item = new RecurringItem
        {
            Title = "Replace HVAC air filter",
            Kind = RecurringItem.KindChore,
            CadenceDays = 90,
            NextDueDate = new DateOnly(2026, 1, 1),
            AutoRenew = false,
        };
        var id = vault.Store.InsertRecurring(item);

        Assert.True(processor.CompleteRecurring(id, new DateOnly(2026, 1, 10)));

        var updated = vault.Store.GetRecurringById(id)!;
        Assert.Equal(new DateOnly(2026, 4, 1), updated.NextDueDate);
        Assert.Equal(new DateOnly(2026, 1, 10), updated.LastPaidDate);
    }
}
