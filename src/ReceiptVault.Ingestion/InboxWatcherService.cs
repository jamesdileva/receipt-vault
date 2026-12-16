using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using ReceiptVault.Core;
using ReceiptVault.Core.Models;

namespace ReceiptVault.Ingestion;

/// <summary>
/// Watches the vault <c>Inbox</c> with <see cref="FileSystemWatcher"/>, debouncing each
/// file ~500 ms (browsers lock files mid-save), then hands it to <see cref="InboxProcessor"/>.
/// </summary>
public sealed class InboxWatcherService(
    VaultPaths paths,
    InboxProcessor processor,
    ILogger<InboxWatcherService> logger) : IDisposable
{
    private static readonly HashSet<string> TempExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tmp", ".crdownload", ".download", ".part", ".partial", ".swp", ".opdownload",
    };

    private readonly ConcurrentDictionary<string, CancellationTokenSource> _pending = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;

    /// <summary>Raised (on a thread-pool thread) for every processed file.</summary>
    public event Action<IngestionResult>? ResultReceived;

    /// <summary>Raised with human-readable status text for the UI status bar.</summary>
    public event Action<string>? StatusChanged;

    public void Start()
    {
        paths.EnsureCreated();
        _watcher?.Dispose();
        _watcher = new FileSystemWatcher(paths.InboxDir, "*.*")
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };
        _watcher.Created += (_, e) => Schedule(e.FullPath);
        _watcher.Changed += (_, e) => Schedule(e.FullPath);
        _watcher.Renamed += (_, e) => Schedule(e.FullPath);
        _watcher.Deleted += (_, e) => Cancel(e.FullPath);
        _watcher.Error += (_, e) =>
        {
            logger.LogWarning(e.GetException(), "Inbox watcher error");
            StatusChanged?.Invoke("Inbox watcher error — try Rescan.");
        };
        StatusChanged?.Invoke($"Watching {paths.InboxDir}");
    }

    public void Stop()
    {
        if (_watcher is not null) _watcher.EnableRaisingEvents = false;
        StatusChanged?.Invoke("Watcher stopped.");
    }

    /// <summary>Process everything already sitting in the inbox (startup + manual Rescan).</summary>
    public async Task<int> RescanAsync(CancellationToken cancellationToken = default)
    {
        paths.EnsureCreated();
        var files = Directory.EnumerateFiles(paths.InboxDir)
            .Where(IsCandidate)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var count = 0;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await processor.ProcessAsync(file, cancellationToken);
            count++;
            ResultReceived?.Invoke(result);
        }
        return count;
    }

    private bool IsCandidate(string path)
    {
        var name = Path.GetFileName(path);
        if (name.StartsWith('~') || name.StartsWith('.')) return false;
        if (TempExtensions.Contains(Path.GetExtension(path))) return false;
        return processor.IsSupported(path);
    }

    private void Schedule(string path)
    {
        if (!IsCandidate(path)) return;

        var cts = new CancellationTokenSource();
        var previous = _pending.AddOrUpdate(path, cts, (_, old) =>
        {
            old.Cancel();
            old.Dispose();
            return cts;
        });

        _ = Task.Run(async () =>
        {
            try
            {
                // Debounce: browsers still writing the file fire Created before we're allowed to read.
                await Task.Delay(500, cts.Token);
                var result = await processor.ProcessAsync(path, cts.Token);
                ResultReceived?.Invoke(result);
            }
            catch (OperationCanceledException) { /* superseded by a newer event for this path */ }
            catch (Exception ex)
            {
                logger.LogError(ex, "Ingestion failed for {File}", Path.GetFileName(path));
                StatusChanged?.Invoke($"Error processing {Path.GetFileName(path)}: {ex.Message}");
            }
            finally
            {
                _pending.TryRemove(KeyValuePair.Create(path, cts));
                if (_pending.TryGetValue(path, out var current) && current == cts) cts.Dispose();
            }
        });
    }

    private void Cancel(string path)
    {
        if (_pending.TryRemove(path, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        foreach (var cts in _pending.Values) { cts.Cancel(); cts.Dispose(); }
        _pending.Clear();
    }
}
