namespace ReceiptVault.Core.Services;

/// <summary>
/// Prepares raw text for the LLM prompt (docs/architecture-suite/04-modules.md M2/M3):
/// at most ~3,000 chars — first page + last page when page separators (<c>\f</c>) are present,
/// otherwise head + tail. The full text always stays in SQLite FTS5; only the prompt is truncated.
/// </summary>
public static class TextTruncator
{
    public const string TruncationMarker = "\n[... middle truncated ...]\n";

    public static string ForLlm(string? text, int maxChars = 3000)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        if (text.Length <= maxChars) return text;

        var headBudget = (int)(maxChars * 0.6);
        var tailBudget = maxChars - headBudget - TruncationMarker.Length;

        var pages = text.Split('\f');
        var headSource = pages.Length > 1 ? pages[0] : text;
        var tailSource = pages.Length > 1 ? pages[^1] : text;

        var head = headSource.Length > headBudget ? headSource[..headBudget] : headSource;
        var tail = tailSource.Length > tailBudget ? tailSource[^tailBudget..] : tailSource;

        // Single short page edge case: head/tail may come from the same text — still fine.
        return head + TruncationMarker + tail;
    }
}
