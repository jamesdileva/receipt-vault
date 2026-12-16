using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ReceiptVault.Core;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;
using ReceiptVault.Ingestion;

namespace ReceiptVault.ViewModels;

/// <summary>
/// Sprint 1 shell: inbox status, documents list, FTS5 full-text search.
/// (Review Card / recurring / email UI arrive in later sprints.)
/// </summary>
public sealed partial class MainViewModel(
    VaultPaths paths,
    IDocumentStore store,
    InboxWatcherService watcher,
    ILogger<MainViewModel> logger) : ObservableObject
{
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _statusMessage = "Starting…";
    [ObservableProperty] private string _watcherStatus = "Watcher not started";
    [ObservableProperty] private int _documentCount;
    [ObservableProperty] private DocumentRecord? _selectedDocument;
    [ObservableProperty] private bool _isBusy;

    public ObservableCollection<DocumentRecord> Documents { get; } = [];
    public string VaultPathDisplay => paths.Root;
    public string InboxPathDisplay => paths.InboxDir;

    public async Task InitializeAsync()
    {
        watcher.ResultReceived += OnResultReceived;
        watcher.StatusChanged += OnWatcherStatus;

        try
        {
            await Task.Run(store.Initialize);
            await ReloadAsync();
            watcher.Start();
            var scanned = await watcher.RescanAsync();
            await ReloadAsync();
            StatusMessage = scanned > 0
                ? $"Ready — scanned inbox ({scanned} file(s)). Drop receipts into {paths.InboxDir}"
                : $"Ready — drop receipts into {paths.InboxDir}";
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Startup failed");
            StatusMessage = $"Startup error: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        await ReloadAsync(StatusMessage = string.IsNullOrWhiteSpace(SearchText)
            ? "Showing all documents."
            : $"Search results for “{SearchText}”.");
    }

    [RelayCommand]
    private async Task ClearSearchAsync()
    {
        SearchText = string.Empty;
        await ReloadAsync("Showing all documents.");
    }

    [RelayCommand]
    private async Task RescanAsync()
    {
        IsBusy = true;
        try
        {
            StatusMessage = "Scanning inbox…";
            var n = await watcher.RescanAsync();
            await ReloadAsync(n > 0 ? "Inbox scan complete." : "Inbox is empty — nothing to file.");
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void OpenVaultFolder()
    {
        try { Process.Start(new ProcessStartInfo(paths.Root) { UseShellExecute = true }); }
        catch (Exception ex) { StatusMessage = $"Couldn't open vault folder: {ex.Message}"; }
    }

    [RelayCommand]
    private void OpenSelectedFile()
    {
        if (SelectedDocument is null) { StatusMessage = "Select a document first."; return; }
        var full = paths.AbsolutePath(SelectedDocument.RelativePath);
        if (!File.Exists(full)) { StatusMessage = $"File not found: {full}"; return; }
        try { Process.Start(new ProcessStartInfo(full) { UseShellExecute = true }); }
        catch (Exception ex) { StatusMessage = $"Couldn't open file: {ex.Message}"; }
    }

    private async Task ReloadAsync(string? status = null)
    {
        IsBusy = true;
        try
        {
            var selectedId = SelectedDocument?.Id;
            var docs = await Task.Run(() => string.IsNullOrWhiteSpace(SearchText)
                ? store.GetAll()
                : store.Search(SearchText));
            var total = await Task.Run(store.Count);

            Documents.Clear();
            foreach (var doc in docs) Documents.Add(doc);
            DocumentCount = total;

            if (selectedId is { } id)
                SelectedDocument = Documents.FirstOrDefault(d => d.Id == id);

            if (status is not null) StatusMessage = status;
        }
        finally { IsBusy = false; }
    }

    private void OnResultReceived(IngestionResult result)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        _ = dispatcher.InvokeAsync(async () =>
        {
            StatusMessage = result.Message;
            if (result.Document is not null)
            {
                await ReloadAsync();
                SelectedDocument = Documents.FirstOrDefault(d => d.Id == result.Document.Id) ?? SelectedDocument;
            }
            else if (result.Status == IngestionStatus.Failed)
            {
                await ReloadAsync();
            }
        });
    }

    private void OnWatcherStatus(string status)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        _ = dispatcher.InvokeAsync(() => WatcherStatus = status);
    }
}
