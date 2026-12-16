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

    private readonly ConcurrentDictionary<string, System.Threading.Timer> _pending = new(StringComparer.OrdinalIgnoreCase);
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

        // Debounce with a per-file timer: each new event resets the 500 ms countdown
        // (browsers still writing the file fire Created before we're allowed to read).
        // Timer-based (not CancellationTokenSource) so a superseded schedule can never
        // touch a disposed token — a race the CTS version hit in the Sprint 2 smoke test.
        var timer = _pending.GetOrAdd(path, p => new System.Threading.Timer(
            async _ =>
            {
                _pending.TryRemove(p, out var self);
                self?.Dispose();
                await RunAsync(p);
            }, path, Timeout.Infinite, Timeout.Infinite));
        timer.Change(500, Timeout.Infinite);
    }

    private async Task RunAsync(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var result = await processor.ProcessAsync(path);
            ResultReceived?.Invoke(result);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ingestion failed for {File}", Path.GetFileName(path));
            StatusChanged?.Invoke($"Error processing {Path.GetFileName(path)}: {ex.Message}");
        }
    }

    private void Cancel(string path)
    {
        if (_pending.TryRemove(path, out var timer))
        {
            timer.Change(Timeout.Infinite, Timeout.Infinite);
            timer.Dispose();
        }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        foreach (var timer in _pending.Values) timer.Dispose();
        _pending.Clear();
    }
}
