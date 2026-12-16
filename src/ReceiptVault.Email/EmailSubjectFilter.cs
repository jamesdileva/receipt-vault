namespace ReceiptVault.Email;

/// <summary>
/// Pitfall #8 (split shipments): Amazon sends an "Ordered" email, then "Shipped"
/// notices with partial totals. Prefer order-confirmation / final-details / invoice
/// subjects; skip pure shipping notices unless a strong receipt term is also present.
/// </summary>
public static class EmailSubjectFilter
{
    // Deliberately specific: a bare "your order" would also match shipping notices.
    private static readonly string[] StrongReceiptTerms =
    [
        "invoice", "final details", "order confirmation", "receipt", "payment received",
    ];

    public static bool ShouldSync(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject)) return true;
        var lower = subject.ToLowerInvariant();

        var hasStrongTerm = StrongReceiptTerms.Any(t => lower.Contains(t));
        if (hasStrongTerm) return true;

        return !(lower.Contains("shipped") || lower.Contains("on its way") || lower.Contains("out for delivery"));
    }
}
