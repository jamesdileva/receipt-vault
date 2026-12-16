using System.Text.RegularExpressions;

namespace ReceiptVault.Core.Services;

/// <summary>
/// Double-charge guard beyond the file hash (Sprint 6): the same receipt arriving twice in
/// different forms (PDF download + screenshot) has different bytes — and a different hash —
/// but the same Vendor+Date+Total and near-identical extracted text. Jaccard similarity over
/// normalized word tokens distinguishes that from two genuinely separate same-day purchases
/// at the same price (similar metadata, different line items).
/// </summary>
public static partial class DuplicateHeuristic
{
    /// <summary>Similarity at/above which two texts are treated as the same receipt.</summary>
    public const double SameReceiptThreshold = 0.85;

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex TokenRegex();

    public static HashSet<string> Tokenize(string? text)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) return tokens;
        foreach (Match match in TokenRegex().Matches(text.ToLowerInvariant()))
            tokens.Add(match.Value);
        return tokens;
    }

    /// <summary>Jaccard similarity |A∩B| / |A∪B| over normalized tokens (0..1).</summary>
    public static double Similarity(string? left, string? right)
    {
        var a = Tokenize(left);
        var b = Tokenize(right);
        if (a.Count == 0 || b.Count == 0) return 0;
        var intersection = a.Count(b.Contains);
        var union = a.Count + b.Count - intersection;
        return union == 0 ? 0 : (double)intersection / union;
    }

    public static bool IsSameReceiptText(string? left, string? right) =>
        Similarity(left, right) >= SameReceiptThreshold;
}
