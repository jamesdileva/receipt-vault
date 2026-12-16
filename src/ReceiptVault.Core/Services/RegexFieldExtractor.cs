using System.Globalization;
using System.Text.RegularExpressions;
using ReceiptVault.Core.Models;

namespace ReceiptVault.Core.Services;

/// <summary>
/// Deterministic field extraction from raw OCR/PDF text — the always-on baseline
/// (docs/architecture-suite/04-modules.md M3). Sprint 2 cross-checks LLM output against this.
/// </summary>
public static partial class RegexFieldExtractor
{
    private const string AmountPattern = @"([0-9]{1,3}(?:,[0-9]{3})*\.[0-9]{2}|[0-9]+\.[0-9]{2})";

    // Highest-signal labels first; plain "Total" is the last resort (it also appears in "Subtotal").
    private static readonly string[] TotalLabels =
    [
        @"grand\s*total",
        @"total\s*amount",
        @"amount\s*due",
        @"balance\s*due",
        @"payment\s*due",
        @"total",
    ];

    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd",
        "yyyy/MM/dd",
        "M/d/yyyy",
        "MM/dd/yyyy",
        "M/d/yy",
        "dd MMM yyyy",
        "dd MMMM yyyy",
        "MMM d, yyyy",
        "MMMM d, yyyy",
        "d MMM yyyy",
    ];

    [GeneratedRegex(@"\b\d{4}-\d{1,2}-\d{1,2}\b")]
    private static partial Regex IsoDateRegex();

    [GeneratedRegex(@"\b\d{1,2}/\d{1,2}/\d{4}\b")]
    private static partial Regex SlashDateRegex();

    [GeneratedRegex(@"\b\d{1,2}\s+(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)[a-z]*\s+\d{4}\b", RegexOptions.IgnoreCase)]
    private static partial Regex WrittenDateRegex();

    [GeneratedRegex(@"\b(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)[a-z]*\s+\d{1,2},?\s+\d{4}\b", RegexOptions.IgnoreCase)]
    private static partial Regex WrittenDateUsRegex();

    public static ExtractedFields Extract(string? rawText)
    {
        var text = rawText ?? string.Empty;
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();

        var (total, currency) = ExtractTotal(lines);
        return new ExtractedFields(
            Vendor: ExtractVendor(lines),
            PurchaseDate: ExtractDate(text),
            TotalAmount: total,
            Currency: currency,
            ItemsSummary: ExtractItemsSummary(lines));
    }

    public static DateOnly? ExtractDate(string text)
    {
        foreach (var regex in new[] { IsoDateRegex(), SlashDateRegex(), WrittenDateRegex(), WrittenDateUsRegex() })
        {
            foreach (Match m in regex.Matches(text))
            {
                if (TryParseDate(m.Value, out var date)) return date;
            }
        }
        return null;
    }

    private static bool TryParseDate(string candidate, out DateOnly date)
    {
        if (DateTime.TryParseExact(candidate, DateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces, out var parsed))
        {
            date = DateOnly.FromDateTime(parsed);
            return true;
        }

        // Ambiguous slash dates: M/d/yyyy in DateFormats already covers US style.
        // Fall back to d/M/yyyy only when US parsing failed (e.g. 25/12/2026).
        if (DateTime.TryParseExact(candidate, "d/M/yyyy", CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces, out parsed))
        {
            date = DateOnly.FromDateTime(parsed);
            return true;
        }

        date = default;
        return false;
    }

    public static (decimal? Total, string Currency) ExtractTotal(string text) =>
        ExtractTotal(text.Split('\n').Select(l => l.Trim()).ToArray());

    private static (decimal? Total, string Currency) ExtractTotal(string[] lines)
    {
        foreach (var label in TotalLabels)
        {
            // (?<![A-Za-z]) rather than \b at the start: OCR/rendered text often concatenates
            // lines ("...42.50Total: $42.50") where \b before "Total" fails after a digit,
            // while still rejecting "Subtotal" (preceded by a letter).
            var regex = new Regex(
                $@"(?i)(?<![A-Za-z]){label}\b[^0-9$€£]{{0,20}}(USD|EUR|GBP|\$|€|£)?\s*{AmountPattern}");
            foreach (var line in lines)
            {
                // Never mistake a subtotal/tax/change line for the grand total.
                if (line.Contains("subtotal", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("sub total", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("cash", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("change", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("tendered", StringComparison.OrdinalIgnoreCase))
                    continue;

                var m = regex.Match(line);
                if (!m.Success) continue;

                var amountText = m.Groups[2].Value.Replace(",", string.Empty);
                if (decimal.TryParse(amountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
                {
                    return (amount, DetectCurrency(line));
                }
            }
        }
        return (null, "USD");
    }

    private static string DetectCurrency(string line)
    {
        if (line.Contains('€') || line.Contains("EUR", StringComparison.OrdinalIgnoreCase)) return "EUR";
        if (line.Contains('£') || line.Contains("GBP", StringComparison.OrdinalIgnoreCase)) return "GBP";
        return "USD";
    }

    public static string ExtractVendor(string[] lines)
    {
        foreach (var line in lines.Take(8))
        {
            var candidate = line.Trim().TrimEnd(',', '-', ':');
            if (candidate.Length < 2 || candidate.Length > 50) continue;
            if (candidate.Contains('@') || candidate.Contains("http", StringComparison.OrdinalIgnoreCase) ||
                candidate.Contains("www.", StringComparison.OrdinalIgnoreCase)) continue;
            if (IsoDateRegex().IsMatch(candidate) || SlashDateRegex().IsMatch(candidate)) continue;
            if (candidate.All(char.IsDigit)) continue;
            if (Regex.IsMatch(candidate, @"(?i)\b(total|invoice|receipt|order)\b") &&
                candidate.Split(' ').Length <= 2) continue;
            return candidate;
        }
        return "Unknown Vendor";
    }

    public static string? ExtractItemsSummary(string[] lines)
    {
        string? fallback = null;
        foreach (var rawLine in lines.Skip(1))
        {
            var line = rawLine.Trim();
            if (line.Length < 5 || line.Length > 70) continue;
            if (!Regex.IsMatch(line, @"[A-Za-z]")) continue;
            if (Regex.IsMatch(line, @"(?i)\b(subtotal|total|tax|payment|thank|invoice|order\s*#|amount\s*due)\b")) continue;
            if (line.All(c => char.IsDigit(c) || char.IsWhiteSpace(c) || char.IsPunctuation(c))) continue;

            // Prefer a line that looks like an item (letters + a digit, e.g. "RTX 3060 Ti").
            if (Regex.IsMatch(line, @"[A-Za-z]") && Regex.IsMatch(line, @"\d")) return line;
            fallback ??= line;
        }
        return fallback ?? "Receipt";
    }
}
