namespace ReceiptVault.Core.Models;

/// <summary>
/// A recurring bill, subscription, or repeat chore (Sprint 3). Mirrors <c>recurring_items</c>
/// (+ v3 last-cycle columns). Chores share the same engine — cadence + next due date —
/// they just have no invoice to match (mark done manually).
/// </summary>
public sealed class RecurringItem
{
    public const string KindSubscription = "subscription";
    public const string KindBill = "bill";
    public const string KindChore = "chore";

    public long Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Vendor { get; set; }
    public string Kind { get; set; } = KindBill;
    public decimal? Amount { get; set; }
    public int CadenceDays { get; set; } = 30;
    public DateOnly NextDueDate { get; set; }
    public bool AutoRenew { get; set; } = true;
    public string? Notes { get; set; }

    /// <summary>Amount of the most recently matched invoice (price-change baseline).</summary>
    public decimal? LastAmount { get; set; }
    public DateOnly? LastPaidDate { get; set; }
    public long? LastDocumentId { get; set; }

    public string DisplayText =>
        $"{NextDueDate:yyyy-MM-dd}  {Title}" +
        (string.IsNullOrWhiteSpace(Vendor) ? string.Empty : $" ({Vendor})") +
        (Amount is { } a ? $"  {a:0.00}" : string.Empty) +
        $"  [{Kind}]";
}
