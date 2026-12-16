using Microsoft.Extensions.Logging.Abstractions;
using ReceiptVault.Core.Models;
using ReceiptVault.Extraction;
using ReceiptVault.Ingestion;

namespace ReceiptVault.Tests;

public sealed class InboxWatcherTests
{
    [Fact]
    public async Task Watcher_NewFileInInbox_FilesItAfterDebounce()
    {
        using var vault = new TestVault();
        using var processor = new InboxProcessor(
            vault.Paths, vault.Store,
            new TextExtractionService(NullLogger<TextExtractionService>.Instance),
            NullLogger<InboxProcessor>.Instance);
        using var watcher = new InboxWatcherService(
            vault.Paths, processor, NullLogger<InboxWatcherService>.Instance);

        var filed = new TaskCompletionSource<IngestionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.ResultReceived += result =>
        {
            if (result.Status == IngestionStatus.Filed) filed.TrySetResult(result);
        };

        watcher.Start();
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(vault.Paths.InboxDir, "watched.txt"),
                "ACME PARTS STORE\n2026-12-15\nThermal Paste Tube 12.99\nTotal: $42.50\n");

            var result = await filed.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(42.50m, result.Document!.TotalAmount);
            Assert.Equal(1, vault.Store.Count());
        }
        finally
        {
            watcher.Stop();
        }
    }
}
