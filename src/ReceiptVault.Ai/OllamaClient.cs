using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;
using ReceiptVault.Core.Services;

namespace ReceiptVault.Ai;

/// <summary>
/// Ollama <c>/api/generate</c> client with <c>format:"json"</c> (docs/architecture-suite/04-modules.md M3).
/// Any failure — Ollama down, timeout, bad JSON — returns <c>null</c> so the caller queues for retry;
/// the document was already filed from regex extraction and never blocks on the LLM.
/// </summary>
public sealed class OllamaClient : IAiExtractionService
{
    private readonly HttpClient _http;
    private readonly OllamaOptions _options;
    private readonly ILogger<OllamaClient> _logger;

    public OllamaClient(OllamaOptions options, ILogger<OllamaClient> logger)
        : this(new HttpClient(), options, logger)
    {
    }

    public OllamaClient(HttpClient httpClient, OllamaOptions options, ILogger<OllamaClient> logger)
    {
        _http = httpClient;
        _options = options;
        _logger = logger;
    }

    public async Task<AiExtractionResult?> TryExtractAsync(string promptText, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(promptText)) return null;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds)));

        try
        {
            var request = new
            {
                model = _options.Model,
                prompt = BuildPrompt(promptText),
                stream = false,
                format = "json",
                options = new { temperature = 0 },
            };

            var url = _options.BaseUrl.TrimEnd('/') + "/api/generate";
            using var response = await _http.PostAsJsonAsync(url, request, timeoutCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Ollama returned {Status}; enrichment will retry later", (int)response.StatusCode);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token);
            if (!doc.RootElement.TryGetPropertyCaseInsensitive("response", out var responseElement) ||
                responseElement.ValueKind != JsonValueKind.String)
            {
                _logger.LogWarning("Ollama response had no JSON payload");
                return null;
            }

            return ParseAiJson(responseElement.GetString());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogWarning("Ollama enrichment unavailable ({Message}); queued for retry", ex.Message);
            return null;
        }
    }

    internal static string BuildPrompt(string text) => $"""
        You extract structured data from a receipt, invoice, bill or warranty document.
        Return ONLY a JSON object with exactly these keys:
        - "vendor": string, merchant name (e.g. "Amazon")
        - "date": string "YYYY-MM-DD" purchase/invoice date, or null
        - "total_amount": number, the grand TOTAL the customer paid (not subtotal, not tax,
          not reward points, not order id), or null
        - "currency": "USD"/"EUR"/"GBP" etc., or null
        - "category": one of "Hardware", "Software/Subscription", "Utilities", "Groceries",
          "Medical", "Auto", "Other"
        - "document_type": one of "receipt", "subscription", "warranty"
        - "billing_cycle": "Monthly", "Quarterly" or "Yearly" for recurring bills, else null
        - "warranty_months": integer warranty duration in months if stated, else null
        - "items_summary": one short line describing what was bought

        DOCUMENT TEXT:
        <<<DOCUMENT
        {text}
        DOCUMENT>>>
        """;

    internal AiExtractionResult? ParseAiJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        var start = json.IndexOf('{');
        var end = json.LastIndexOf('}');
        if (start < 0 || end <= start) return null;

        try
        {
            using var doc = JsonDocument.Parse(json[start..(end + 1)]);
            var root = doc.RootElement;

            return new AiExtractionResult(
                Vendor: GetString(root, "vendor"),
                PurchaseDate: ParseDate(GetString(root, "date")),
                TotalAmount: GetDecimal(root, "total_amount"),
                Currency: NormalizeCurrency(GetString(root, "currency")),
                Category: EnrichmentMerger.Normalize(GetString(root, "category"), EnrichmentMerger.Categories),
                DocType: NormalizeDocType(GetString(root, "document_type")),
                BillingCycle: EnrichmentMerger.Normalize(GetString(root, "billing_cycle"), EnrichmentMerger.BillingCycles),
                WarrantyMonths: GetInt(root, "warranty_months"),
                ItemsSummary: GetString(root, "items_summary"));
        }
        catch (JsonException ex)
        {
            _logger.LogWarning("Could not parse LLM JSON: {Message}", ex.Message);
            return null;
        }
    }

    private static string? NormalizeDocType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim().ToLowerInvariant();
        if (v.Contains("subscription") || v.Contains("recurring") || v.Contains("bill")) return "subscription";
        if (v.Contains("warranty") || v.Contains("manual")) return "warranty";
        return "receipt";
    }

    private static string? NormalizeCurrency(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim().Trim('$', '€', '£').ToUpperInvariant();
        return v.Length is 3 or 0 ? (v.Length == 3 ? v : null) : null;
    }

    private static DateOnly? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string[] formats = ["yyyy-MM-dd", "MM/dd/yyyy", "M/d/yyyy", "dd MMM yyyy", "MMM d, yyyy"];
        return DateTime.TryParseExact(value.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
            ? DateOnly.FromDateTime(dt)
            : null;
    }

    private static string? GetString(JsonElement root, string name) =>
        TryGetPropertyCaseInsensitive(root, name, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static decimal? GetDecimal(JsonElement root, string name)
    {
        if (!TryGetPropertyCaseInsensitive(root, name, out var el)) return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var d)) return d;
        if (el.ValueKind == JsonValueKind.String)
        {
            var cleaned = el.GetString()!.Replace("$", "").Replace(",", "").Trim();
            return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null;
        }
        return null;
    }

    private static int? GetInt(JsonElement root, string name)
    {
        if (!TryGetPropertyCaseInsensitive(root, name, out var el)) return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var i)) return i;
        if (el.ValueKind == JsonValueKind.String &&
            int.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        return null;
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement root, string name, out JsonElement value)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }
}

internal static class JsonElementExtensions
{
    public static bool TryGetPropertyCaseInsensitive(this JsonElement root, string name, out JsonElement value)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }
}
