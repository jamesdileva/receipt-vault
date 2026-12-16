using ReceiptVault.Core.Models;

namespace ReceiptVault.Core.Services;

/// <summary>
/// Decides whether a document looks like a recurring bill/subscription invoice and
/// which existing recurring item it pays. Pure logic — the processor applies the effects.
/// </summary>
public static class RecurringMatcher
{
    public const string FlagPriceIncrease = "price_increase";
    public const string FlagPriceDecrease = "price_decrease";

    /// <summary>Subscription/bill documents participate in auto-matching; one-off receipts don't.</summary>
    public static bool IsRecurringDocument(DocumentRecord doc) =>
        doc.DocType == "subscription" ||
        !string.IsNullOrWhiteSpace(doc.BillingCycle) ||
        doc.Category == "Software/Subscription" ||
        doc.Category == "Utilities";

    public static string KindForDocument(DocumentRecord doc) =>
        doc.DocType == "subscription" || doc.Category == "Software/Subscription"
            ? RecurringItem.KindSubscription
            : RecurringItem.KindBill;

    /// <summary>
    /// Best vendor match whose due date is plausible for this invoice: not more than one
    /// cycle early (a one-off purchase from the same vendor shouldn't close a far-future cycle),
    /// overdue items always eligible; closest due date wins. Chores never auto-match.
    /// </summary>
    public static RecurringItem? FindMatch(IReadOnlyList<RecurringItem> items, DocumentRecord doc)
    {
        RecurringItem? best = null;
        var bestDistance = int.MaxValue;

        foreach (var item in items)
        {
            if (item.Kind == RecurringItem.KindChore) continue;
            if (!VendorMatches(item.Vendor, doc.Vendor) && !VendorMatches(item.Title, doc.Vendor)) continue;

            var earlyWindow = Math.Max(31, item.CadenceDays);
            var daysUntilDue = item.NextDueDate.DayNumber - doc.PurchaseDate.DayNumber;
            if (daysUntilDue > earlyWindow) continue;

            var distance = Math.Abs(daysUntilDue);
            if (distance < bestDistance)
            {
                best = item;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>Normalized vendor equality, tolerant of suffixes ("Spotify" vs "Spotify USA").</summary>
    public static bool VendorMatches(string? itemVendor, string? docVendor)
    {
        var a = Normalize(itemVendor);
        var b = Normalize(docVendor);
        if (a.Length == 0 || b.Length == 0) return false;
        return a == b ||
               b.StartsWith(a, StringComparison.Ordinal) ||
               a.StartsWith(b, StringComparison.Ordinal);
    }

    private static string Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : new string(value.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
}
