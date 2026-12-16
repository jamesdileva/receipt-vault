using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace ReceiptVault.Email;

/// <summary>
/// HTML-email → clean plain text for the LLM/regex pipeline, plus the render-safe HTML
/// used for the visual PDF archive (Sprint 4). Strips script/style, kills external
/// images (tracking pixels), and cuts forwarded-message headers so the parser sees
/// the merchant's original receipt, not the forwarder's headers.
/// </summary>
public static partial class HtmlEmailTextExtractor
{
    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BrRegex();

    [GeneratedRegex(@"</(p|div|tr|li|h[1-6]|table|blockquote|section|article)>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockCloseRegex();

    [GeneratedRegex(@"(?im)^\s*[-=_]{3,}.*forwarded message.*$|^\s*begin forwarded message.*$")]
    private static partial Regex ForwardedDividerRegex();

    public static string ExtractCleanText(string? html, string? plainTextFallback)
    {
        var text = !string.IsNullOrWhiteSpace(html)
            ? HtmlToText(html)
            : plainTextFallback ?? string.Empty;
        return NormalizeLines(StripForwarded(text));
    }

    /// <summary>Remove everything above the forwarded-message divider (merchant original stays).</summary>
    public static string StripForwarded(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var match = ForwardedDividerRegex().Match(text);
        return match.Success ? text[(match.Index + match.Length)..] : text;
    }

    /// <summary>
    /// Make HTML safe to render for the PDF archive: scripts/frames/forms removed,
    /// external image sources (tracking pixels) stripped. Inline data: images stay.
    /// </summary>
    public static string SanitizeHtmlForRender(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return "<html><body></body></html>";

        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        RemoveNodes(doc, "//script|//style|//noscript|//iframe|//object|//embed|//form");

        foreach (var img in doc.DocumentNode.SelectNodes("//img") ?? Enumerable.Empty<HtmlNode>())
        {
            var src = img.GetAttributeValue("src", string.Empty).Trim();
            if (src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                src.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                src.StartsWith("//", StringComparison.Ordinal))
            {
                img.SetAttributeValue("src", string.Empty);
            }
        }

        var outer = doc.DocumentNode.OuterHtml;
        return outer.Contains("<html", StringComparison.OrdinalIgnoreCase)
            ? outer
            : $"<html><body>{outer}</body></html>";
    }

    private static string HtmlToText(string html)
    {
        var prepared = BlockCloseRegex().Replace(BrRegex().Replace(html, "\n"), "\n");
        var doc = new HtmlDocument();
        doc.LoadHtml(prepared);
        RemoveNodes(doc, "//script|//style|//noscript");
        var text = doc.DocumentNode.InnerText;
        return HtmlEntity.DeEntitize(text);
    }

    private static void RemoveNodes(HtmlDocument doc, string xpath)
    {
        var nodes = doc.DocumentNode.SelectNodes(xpath);
        if (nodes is null) return;
        foreach (var node in nodes.ToArray())
            node.Remove();
    }

    private static string NormalizeLines(string text)
    {
        var lines = new List<string>();
        var blankRun = 0;
        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (line.Trim().Length == 0)
            {
                blankRun++;
                if (blankRun > 1) continue;
                lines.Add(string.Empty);
                continue;
            }
            blankRun = 0;
            lines.Add(line);
        }
        return string.Join("\n", lines).Trim();
    }
}
