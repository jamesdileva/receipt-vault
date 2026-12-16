using System.Globalization;
using System.Text.RegularExpressions;

namespace ReceiptVault.Core.Services;

/// <summary>
/// Canonical archive file name: <c>YYYY-MM-DD_Vendor_ItemSummary_Amount.ext</c>
/// e.g. <c>2026-12-15_Amazon_RTX3060_249.99.pdf</c>. Amount/summary segments are
/// omitted when unknown rather than faked.
/// </summary>
public static partial class Renamer
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    public static string BuildFileName(DateOnly date, string? vendor, string? itemsSummary, decimal? totalAmount, string extension)
    {
        var parts = new List<string> { date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };

        var v = Sanitize(vendor);
        if (v.Length > 0) parts.Add(v);

        var s = Sanitize(itemsSummary, maxLength: 40);
        if (s.Length > 0) parts.Add(s);

        if (totalAmount is { } amount)
            parts.Add(amount.ToString("0.00", CultureInfo.InvariantCulture));

        var ext = string.IsNullOrWhiteSpace(extension)
            ? string.Empty
            : extension.StartsWith('.') ? extension : "." + extension;

        return SanitizeFileName(string.Join("_", parts)) + ext.ToLowerInvariant();
    }

    /// <summary>Make a string safe for use as a file-name segment.</summary>
    public static string Sanitize(string? value, int maxLength = 60)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var chars = value.Trim().Select(c =>
            Path.GetInvalidFileNameChars().Contains(c) ? '-' : c);
        var cleaned = WhitespaceRegex().Replace(new string(chars.ToArray()), "_");
        cleaned = cleaned.Trim('_', '-', '.', ' ');
        cleaned = Regex.Replace(cleaned, "_+", "_");
        if (cleaned.Length > maxLength) cleaned = cleaned[..maxLength].TrimEnd('_', '-', '.', ' ');
        return cleaned;
    }

    private static string SanitizeFileName(string value)
    {
        var chars = value.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c);
        return new string(chars.ToArray()).Trim('.', ' ');
    }
}
