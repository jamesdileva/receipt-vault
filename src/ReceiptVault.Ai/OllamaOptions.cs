namespace ReceiptVault.Ai;

/// <summary>Local Ollama endpoint + model. Defaults: localhost, llama3.1:8b (blueprint-approved 8B JSON model).</summary>
public sealed record OllamaOptions(
    string BaseUrl = "http://localhost:11434",
    string Model = "llama3.1:8b",
    int TimeoutSeconds = 120);
