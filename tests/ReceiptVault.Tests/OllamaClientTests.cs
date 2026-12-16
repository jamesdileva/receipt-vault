using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using ReceiptVault.Ai;

namespace ReceiptVault.Tests;

public sealed class OllamaClientTests
{
    private sealed class StubHandler(HttpStatusCode status, string body, Exception? failure = null)
        : HttpMessageHandler
    {
        public string? LastRequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequestBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            if (failure is not null) throw failure;
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }
    }

    private static OllamaClient Client(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new OllamaOptions(), NullLogger<OllamaClient>.Instance);

    [Fact]
    public async Task TryExtract_ParsesOllamaJsonResponse()
    {
        const string inner =
            "{\"vendor\":\"Acme\",\"date\":\"2026-12-15\",\"total_amount\":42.50,\"currency\":\"USD\"," +
            "\"category\":\"Hardware\",\"document_type\":\"receipt\",\"billing_cycle\":null," +
            "\"warranty_months\":24,\"items_summary\":\"Thermal Paste\"}";
        var body = "{\"response\":" + System.Text.Json.JsonSerializer.Serialize(inner) + ",\"done\":true}";
        var handler = new StubHandler(HttpStatusCode.OK, body);

        var result = await Client(handler).TryExtractAsync("Acme receipt text");

        Assert.NotNull(result);
        Assert.Equal("Acme", result!.Vendor);
        Assert.Equal(new DateOnly(2026, 12, 15), result.PurchaseDate);
        Assert.Equal(42.50m, result.TotalAmount);
        Assert.Equal("Hardware", result.Category);
        Assert.Equal(24, result.WarrantyMonths);
        Assert.Contains("\"format\":\"json\"", handler.LastRequestBody);
        Assert.Contains("llama3.1:8b", handler.LastRequestBody);
    }

    [Fact]
    public async Task TryExtract_OllamaUnreachable_ReturnsNull()
    {
        var handler = new StubHandler(HttpStatusCode.OK, string.Empty,
            new HttpRequestException("Connection refused"));
        Assert.Null(await Client(handler).TryExtractAsync("receipt text"));
    }

    [Fact]
    public async Task TryExtract_HttpError_ReturnsNull()
    {
        var handler = new StubHandler(HttpStatusCode.InternalServerError, "boom");
        Assert.Null(await Client(handler).TryExtractAsync("receipt text"));
    }

    [Fact]
    public async Task TryExtract_GarbagePayload_ReturnsNull()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{\"response\":\"not json at all\"}");
        Assert.Null(await Client(handler).TryExtractAsync("receipt text"));
    }
}
