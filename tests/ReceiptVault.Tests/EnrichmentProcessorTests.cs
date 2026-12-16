using Microsoft.Extensions.Logging.Abstractions;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;
using ReceiptVault.Extraction;
using ReceiptVault.Ingestion;

namespace ReceiptVault.Tests;

public sealed class EnrichmentProcessorTests
{
    private sealed class StubAi : IAiExtractionService
    {
        public Func<string, AiExtractionResult?> Handler { get; set; } = _ => null;
        public string? LastPrompt { get; private set; }

        public Task<AiExtractionResult?> TryExtractAsync(string promptText, CancellationToken cancellationToken = default)
        {
            LastPrompt = promptText;
            return Task.FromResult(Handler(promptText));
        }
    }

    [Fact]
    public async Task Offline_StaysQueued_ThenDrainsWithMismatchFlaggedAndDeadlines()
    {
        using var vault = new TestVault();
        var doc = vault.SampleDocument();
        var id = vault.Store.Insert(doc);
        vault.Store.EnqueueEnrichment(id);

        var ai = new StubAi();
        using var processor = new EnrichmentProcessor(
            vault.Store, ai, NullLogger<EnrichmentProcessor>.Instance);

        // 1) Ollama down: nothing enriched, row stays pending with an attempt recorded.
        var enrichedWhileDown = await processor.ProcessPendingAsync();
        Assert.Equal(0, enrichedWhileDown);
        Assert.Contains(id, vault.Store.GetPendingEnrichmentIds());
        Assert.Equal(1, vault.Store.GetEnrichmentAttempts(id));
        Assert.Equal(42.50m, vault.Store.GetById(id)!.TotalAmount); // regex fields untouched

        // 2) Ollama back, but it hallucinates the total: regex wins, mismatch flagged.
        ai.Handler = _ => new AiExtractionResult(
            Vendor: "Acme", PurchaseDate: doc.PurchaseDate, TotalAmount: 999.99m, Currency: "USD",
            Category: "Hardware", DocType: "receipt", BillingCycle: null,
            WarrantyMonths: null, ItemsSummary: "Thermal Paste Tube");

        var enriched = await processor.ProcessPendingAsync();
        Assert.Equal(1, enriched);
        Assert.Empty(vault.Store.GetPendingEnrichmentIds());

        var updated = vault.Store.GetById(id)!;
        Assert.Equal(42.50m, updated.TotalAmount);
        Assert.Contains("total_mismatch", updated.ReviewFlags);
        Assert.Equal("Hardware", updated.Category);
        Assert.Equal(doc.PurchaseDate.AddMonths(12), updated.WarrantyExpires); // Hardware default
        Assert.Equal(doc.PurchaseDate.AddDays(30), updated.ReturnExpires);
        Assert.True(updated.NeedsReview);
    }

    [Fact]
    public async Task EnrichedSubscription_CreatesRecurringItem()
    {
        using var vault = new TestVault();
        var doc = vault.SampleDocument();
        doc.TotalAmount = 11.99m; // regex total agrees with the LLM below (merger keeps regex on conflict)
        var id = vault.Store.Insert(doc);
        vault.Store.EnqueueEnrichment(id);

        var ai = new StubAi
        {
            Handler = _ => new AiExtractionResult(
                Vendor: "Spotify", PurchaseDate: doc.PurchaseDate, TotalAmount: 11.99m, Currency: "USD",
                Category: "Software/Subscription", DocType: "subscription", BillingCycle: "Monthly",
                WarrantyMonths: null, ItemsSummary: "Premium subscription"),
        };
        using var processor = new EnrichmentProcessor(
            vault.Store, ai, NullLogger<EnrichmentProcessor>.Instance,
            new RecurringProcessor(vault.Store, NullLogger<RecurringProcessor>.Instance));

        Assert.Equal(1, await processor.ProcessPendingAsync());

        var item = Assert.Single(vault.Store.GetAllRecurring());
        Assert.Equal("Spotify", item.Title);
        Assert.Equal(11.99m, item.Amount);
        Assert.Equal(30, item.CadenceDays);
        Assert.Equal(doc.PurchaseDate.AddDays(30), item.NextDueDate);
        Assert.Single(vault.Store.GetPayments(item.Id));
    }

    [Fact]
    public async Task FiledDocument_IsQueuedWithReturnDeadline()
    {
        using var vault = new TestVault();
        using var processor = new InboxProcessor(
            vault.Paths, vault.Store,
            new TextExtractionService(NullLogger<TextExtractionService>.Instance),
            NullLogger<InboxProcessor>.Instance);

        var source = Path.Combine(vault.Paths.InboxDir, "receipt.txt");
        await File.WriteAllTextAsync(source, """
            ACME PARTS STORE
            2026-12-15
            Thermal Paste Tube 12.99
            Total: $42.50
            """);

        var result = await processor.ProcessAsync(source);

        Assert.Equal(IngestionStatus.Filed, result.Status);
        Assert.Contains(result.Document!.Id, vault.Store.GetPendingEnrichmentIds());
        Assert.Equal(new DateOnly(2027, 1, 14), result.Document.ReturnExpires);
        Assert.Null(result.Document.ReviewFlags); // regex found date + total
    }
}
