using Microsoft.Extensions.Logging;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;
using ReceiptVault.Core.Services;

namespace ReceiptVault.Ingestion;

/// <summary>Outcome of applying one document to the recurring engine.</summary>
public sealed record RecurringApplyResult(
    bool CreatedItem,
    bool MatchedPayment,
    bool PriceChanged,
    decimal? PreviousAmount,
    decimal? NewAmount,
    string Message);

/// <summary>
/// Applies the recurring engine to documents (Sprint 3): subscription/bill invoices either
/// create a new recurring item or match the closest vendor item — marking the cycle Paid,
/// advancing the next due date, recording the payment, and flagging silent price changes
/// on the document for the Review Card. Idempotent per document (re-applying is a no-op).
/// Called after AI enrichment and after a Review Card save.
/// </summary>
public sealed class RecurringProcessor(IDocumentStore store, ILogger<RecurringProcessor> logger)
{
    public RecurringApplyResult? ApplyDocument(DocumentRecord doc)
    {
        if (!RecurringMatcher.IsRecurringDocument(doc)) return null;

        var items = store.GetAllRecurring();
        if (items.Any(i => i.LastDocumentId == doc.Id)) return null; // already applied

        var match = RecurringMatcher.FindMatch(items, doc);
        return match is null ? CreateItem(doc) : ApplyPayment(doc, match);
    }

    /// <summary>Mark a cycle complete without an invoice (chores, manual bills): advance the due date.</summary>
    public bool CompleteRecurring(long recurringItemId, DateOnly completedDate)
    {
        var item = store.GetRecurringById(recurringItemId);
        if (item is null) return false;

        item.NextDueDate = RecurrenceMath.AdvanceNextDue(item.NextDueDate, item.CadenceDays, completedDate);
        item.LastPaidDate = completedDate;
        store.UpdateRecurring(item);
        logger.LogInformation("Completed recurring '{Title}' on {Date}; next due {Next}",
            item.Title, completedDate, item.NextDueDate);
        return true;
    }

    private RecurringApplyResult CreateItem(DocumentRecord doc)
    {
        var cadence = RecurrenceMath.CadenceDaysForCycle(doc.BillingCycle);
        var item = new RecurringItem
        {
            Title = doc.Vendor,
            Vendor = doc.Vendor,
            Kind = RecurringMatcher.KindForDocument(doc),
            Amount = doc.TotalAmount,
            CadenceDays = cadence,
            NextDueDate = RecurrenceMath.FirstNextDue(doc.PurchaseDate, cadence),
            AutoRenew = true,
            LastAmount = doc.TotalAmount,
            LastPaidDate = doc.PurchaseDate,
            LastDocumentId = doc.Id,
        };
        var id = store.InsertRecurring(item);
        store.InsertRecurringPayment(id, doc.Id, doc.TotalAmount, doc.PurchaseDate);

        var message = $"New recurring {item.Kind} '{item.Title}' — next due {item.NextDueDate:yyyy-MM-dd}.";
        logger.LogInformation("{Message}", message);
        return new RecurringApplyResult(true, false, false, null, doc.TotalAmount, message);
    }

    private RecurringApplyResult ApplyPayment(DocumentRecord doc, RecurringItem item)
    {
        var previousAmount = store.GetPayments(item.Id).FirstOrDefault()?.Amount
                             ?? item.LastAmount ?? item.Amount;

        store.InsertRecurringPayment(item.Id, doc.Id, doc.TotalAmount, doc.PurchaseDate);

        item.Amount = doc.TotalAmount ?? item.Amount;
        item.LastAmount = doc.TotalAmount;
        item.LastPaidDate = doc.PurchaseDate;
        item.LastDocumentId = doc.Id;
        item.NextDueDate = RecurrenceMath.AdvanceNextDue(item.NextDueDate, item.CadenceDays, doc.PurchaseDate);
        store.UpdateRecurring(item);

        var priceChanged = previousAmount.HasValue && doc.TotalAmount.HasValue &&
                           Math.Abs(doc.TotalAmount.Value - previousAmount.Value) > 0.01m;
        if (priceChanged)
        {
            var increase = doc.TotalAmount!.Value > previousAmount!.Value;
            FlagPriceChange(doc, increase ? RecurringMatcher.FlagPriceIncrease : RecurringMatcher.FlagPriceDecrease);
        }

        var message = priceChanged
            ? $"{item.Title} price {(doc.TotalAmount!.Value > previousAmount!.Value ? "increased" : "decreased")}: {previousAmount:0.00} → {doc.TotalAmount:0.00}. Next due {item.NextDueDate:yyyy-MM-dd}."
            : $"{item.Title} cycle marked Paid — next due {item.NextDueDate:yyyy-MM-dd}.";
        logger.LogInformation("{Message}", message);
        return new RecurringApplyResult(false, true, priceChanged, previousAmount, doc.TotalAmount, message);
    }

    private void FlagPriceChange(DocumentRecord doc, string flag)
    {
        var fresh = store.GetById(doc.Id) ?? doc;
        var flags = EnrichmentMerger.SplitFlags(fresh.ReviewFlags)
            .Where(f => f is not (RecurringMatcher.FlagPriceIncrease or RecurringMatcher.FlagPriceDecrease))
            .Append(flag)
            .ToArray();

        store.UpdateDocumentFields(fresh.Id, new DocumentFieldUpdate(
            Vendor: fresh.Vendor,
            PurchaseDate: fresh.PurchaseDate,
            TotalAmount: fresh.TotalAmount,
            Currency: fresh.Currency,
            Category: fresh.Category,
            DocType: fresh.DocType,
            BillingCycle: fresh.BillingCycle,
            WarrantyExpires: fresh.WarrantyExpires,
            ReturnExpires: fresh.ReturnExpires,
            ItemsSummary: fresh.ItemsSummary,
            NeedsReview: true,
            ReviewFlags: string.Join(";", flags)));
    }
}
