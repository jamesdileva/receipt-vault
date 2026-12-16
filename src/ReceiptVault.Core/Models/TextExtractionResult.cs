namespace ReceiptVault.Core.Models;

/// <summary>Raw text from one extractor plus which method produced it ("pdf", "ocr", "text").</summary>
public sealed record TextExtractionResult(string Text, string Method);
