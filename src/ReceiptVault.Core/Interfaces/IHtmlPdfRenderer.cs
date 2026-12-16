namespace ReceiptVault.Core.Interfaces;

/// <summary>
/// Renders an HTML email body to a visual PDF archive (Sprint 4). Implemented with
/// WebView2 in the WPF app. Returns <c>null</c> when rendering is unavailable so the
/// caller can fall back to filing the cleaned plain text instead.
/// MUST block external network requests (tracking pixels) — see 06-security-privacy.md.
/// </summary>
public interface IHtmlPdfRenderer
{
    Task<byte[]?> RenderHtmlToPdfAsync(string html, CancellationToken cancellationToken = default);
}
