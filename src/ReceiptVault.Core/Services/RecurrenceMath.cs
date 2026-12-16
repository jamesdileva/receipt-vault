namespace ReceiptVault.Core.Services;

/// <summary>
/// Pure cadence arithmetic for recurring items (Sprint 3): cycle lengths and
/// "when is the next cycle due after this payment/completion".
/// </summary>
public static class RecurrenceMath
{
    public const int DefaultCadenceDays = 30;

    public static int CadenceDaysForCycle(string? billingCycle) => billingCycle?.Trim().ToLowerInvariant() switch
    {
        "monthly" => 30,
        "quarterly" => 90,
        "yearly" => 365,
        "weekly" => 7,
        _ => DefaultCadenceDays,
    };

    /// <summary>
    /// Advance a due date after a payment/completion on <paramref name="paidDate"/>.
    /// Always moves at least one cycle: paid late → skip every missed cycle to the first
    /// future date; paid early/on time → scheduled date + one cycle (early payment settles
    /// the upcoming cycle, it doesn't pull the following one earlier).
    /// </summary>
    public static DateOnly AdvanceNextDue(DateOnly currentNextDue, int cadenceDays, DateOnly paidDate)
    {
        var cadence = cadenceDays > 0 ? cadenceDays : DefaultCadenceDays;
        var next = currentNextDue;
        if (paidDate < next) return next.AddDays(cadence);
        while (next <= paidDate) next = next.AddDays(cadence);
        return next;
    }

    /// <summary>Create-time next due for a brand-new cycle starting at <paramref name="firstDate"/>.</summary>
    public static DateOnly FirstNextDue(DateOnly firstDate, int cadenceDays) =>
        firstDate.AddDays(cadenceDays > 0 ? cadenceDays : DefaultCadenceDays);
}
