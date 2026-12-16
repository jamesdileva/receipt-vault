using System.IO;
using System.Windows;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ReceiptVault.Core.Interfaces;

namespace ReceiptVault.Services;

/// <summary>
/// Renders sanitized HTML email to a PDF archive with an off-screen WebView2 window
/// on the UI thread (Sprint 4). External network requests are blocked in
/// <c>WebResourceRequested</c> — rendering an old receipt must never leak the
/// user's IP or open-time to a merchant's tracking pixel (06-security-privacy.md).
/// Returns <c>null</c> on any failure; the caller falls back to plain-text filing.
/// </summary>
public sealed class WebView2HtmlPdfRenderer(ILogger<WebView2HtmlPdfRenderer> logger) : IHtmlPdfRenderer, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<byte[]?> RenderHtmlToPdfAsync(string html, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null) return null;

            var completion = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = dispatcher.BeginInvoke(async () =>
            {
                try { completion.SetResult(await RenderOnUiAsync(html, cancellationToken)); }
                catch (Exception ex) { completion.SetException(ex); }
            });
            return await completion.Task;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "WebView2 HTML→PDF rendering failed/unavailable");
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<byte[]?> RenderOnUiAsync(string html, CancellationToken cancellationToken)
    {
        var window = new Window
        {
            Width = 1000,
            Height = 1400,
            Left = -32000,
            Top = -32000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Opacity = 0,
        };

        var webView = new WebView2();
        window.Content = webView;
        window.Show();

        CoreWebView2? core = null;
        EventHandler<CoreWebView2WebResourceRequestedEventArgs>? resourceHandler = null;
        EventHandler<CoreWebView2NavigationCompletedEventArgs>? navigationHandler = null;
        var tempPdf = Path.Combine(Path.GetTempPath(), $"receiptvault-{Guid.NewGuid():N}.pdf");

        try
        {
            await webView.EnsureCoreWebView2Async();
            core = webView.CoreWebView2;

            resourceHandler = (_, e) =>
            {
                var uri = e.Request.Uri;
                if (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    e.Response = core.Environment.CreateWebResourceResponse(
                        new MemoryStream(), 404, "Blocked", string.Empty);
                }
            };
            core.WebResourceRequested += resourceHandler;

            var navigation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            navigationHandler = (_, e) => navigation.TrySetResult(e.IsSuccess);
            core.NavigationCompleted += navigationHandler;

            core.NavigateToString(html);
            await navigation.Task.WaitAsync(cancellationToken);
            await Task.Delay(250, cancellationToken); // let layout/images settle before printing

            var ok = await core.PrintToPdfAsync(tempPdf);
            return ok && File.Exists(tempPdf)
                ? await File.ReadAllBytesAsync(tempPdf, cancellationToken)
                : null;
        }
        finally
        {
            if (core is not null)
            {
                if (resourceHandler is not null) core.WebResourceRequested -= resourceHandler;
                if (navigationHandler is not null) core.NavigationCompleted -= navigationHandler;
            }
            webView.Dispose();
            window.Close();
            try { if (File.Exists(tempPdf)) File.Delete(tempPdf); } catch (IOException) { }
        }
    }

    public void Dispose() => _gate.Dispose();
}
