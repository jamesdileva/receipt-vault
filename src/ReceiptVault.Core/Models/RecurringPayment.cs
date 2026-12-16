namespace ReceiptVault.Core.Models;

/// <summary>One matched invoice against a recurring item (the paid-cycle history).</summary>
public sealed class RecurringPayment
{
    public long Id { get; set; }
    public long RecurringItemId { get; set; }
    public long? DocumentId { get; set; }
    public decimal? Amount { get; set; }
    public DateOnly PaidDate { get; set; }
}
