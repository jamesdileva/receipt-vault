using System.Net.Http;
using System.Text.Json;
using ReceiptVault.Ai;

namespace ReceiptVault.Services;

/// <summary>Answers "is Ollama there, and what can it run?" for the first-run wizard (Sprint 7).</summary>
public static class OllamaProbe
{
    public static async Task<string> CheckAsync(OllamaOptions options, CancellationToken cancellationToken = default)
    {
        var baseUrl = options.BaseUrl.TrimEnd('/');
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));

            var version = await GetVersionAsync(http, baseUrl, timeout.Token);
            if (version is null) return NotDetected(baseUrl);

            var models = await GetModelNamesAsync(http, baseUrl, timeout.Token);
            var modelList = models.Count > 0 ? string.Join(", ", models.Take(6)) : "no models downloaded yet";
            return $"Ollama detected (version {version}) at {baseUrl}. Models: {modelList}. " +
                   $"Receipt Vault will use '{options.Model}'" +
                   (models.Contains(options.Model) ? "." : " — pull it with: ollama pull " + options.Model + " (or set RECEIPTVAULT_OLLAMA_MODEL).");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return NotDetected(baseUrl);
        }
    }

    private static string NotDetected(string baseUrl) =>
        $"Ollama not detected at {baseUrl} — that's fine. Receipt Vault works without it (OCR + regex filing); " +
        "install Ollama from ollama.com later and AI enrichment starts automatically.";

    private static async Task<string?> GetVersionAsync(HttpClient http, string baseUrl, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync($"{baseUrl}/api/version", cancellationToken);
        if (!response.IsSuccessStatusCode) return null;
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return doc.RootElement.TryGetProperty("version", out var version) ? version.GetString() : null;
    }

    private static async Task<List<string>> GetModelNamesAsync(HttpClient http, string baseUrl, CancellationToken cancellationToken)
    {
        var names = new List<string>();
        try
        {
            using var response = await http.GetAsync($"{baseUrl}/api/tags", cancellationToken);
            if (!response.IsSuccessStatusCode) return names;
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            if (doc.RootElement.TryGetProperty("models", out var models))
            {
                foreach (var model in models.EnumerateArray())
                    if (model.TryGetProperty("name", out var name) && name.GetString() is { } modelName)
                        names.Add(modelName);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            // Version already answered — model list is best-effort.
        }
        return names;
    }
}
