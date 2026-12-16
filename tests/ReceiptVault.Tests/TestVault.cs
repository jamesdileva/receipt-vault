using Microsoft.Extensions.Logging.Abstractions;
using ReceiptVault.Core;
using ReceiptVault.Core.Models;
using ReceiptVault.Store;

namespace ReceiptVault.Tests;

/// <summary>Isolated temp vault (synthetic data only) with a disposable store.</summary>
internal sealed class TestVault : IDisposable
{
    public TestVault()
    {
        Root = Path.Combine(Path.GetTempPath(), "ReceiptVaultTests-" + Guid.NewGuid().ToString("N"));
        Paths = new VaultPaths(Root);
        Store = new SqliteDocumentStore(Paths, NullLogger<SqliteDocumentStore>.Instance);
        Store.Initialize();
    }

    public string Root { get; }
    public VaultPaths Paths { get; }
    public SqliteDocumentStore Store { get; }

    public DocumentRecord SampleDocument(string hash = "abc123") => new()
    {
        FileHash = hash,
        RelativePath = @"2026\12\2026-12-15_Acme_Thermal_42.50.txt",
        Vendor = "Acme",
        PurchaseDate = new DateOnly(2026, 12, 15),
        TotalAmount = 42.50m,
        Currency = "USD",
        ItemsSummary = "Thermal Paste Tube",
        RawOcrText = "Acme thermal paste tube total 42.50",
        NeedsReview = true,
    };

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); }
        catch (IOException) { /* temp cleanup is best-effort */ }
        catch (UnauthorizedAccessException) { }
    }
}
