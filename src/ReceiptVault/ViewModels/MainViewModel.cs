using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ReceiptVault.Core;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;
using ReceiptVault.Core.Services;
using ReceiptVault.Ingestion;

namespace ReceiptVault.ViewModels;

/// <summary>
/// Sprint 2 shell: Documents (FTS5 search), Review Card (editable, amber-flagged
/// uncertainties, confirm to clear), Active Warranties. A 60-second timer drains
/// the AI enrichment queue so documents filed while Ollama was down enrich automatically.
/// </summary>
public sealed partial class MainViewModel(
    VaultPaths paths,
    IDocumentStore store,
    InboxWatcherService watcher,
    EnrichmentProcessor enrichment,
    RecurringProcessor recurring,
    ILogger<MainViewModel> logger) : ObservableObject
{
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _statusMessage = "Starting…";
    [ObservableProperty] private string _watcherStatus = "Watcher not started";
    [ObservableProperty] private int _documentCount;
    [ObservableProperty] private int _reviewCount;
    [ObservableProperty] private int _warrantyCount;
    [ObservableProperty] private DocumentRecord? _selectedDocument;
    [ObservableProperty] private DocumentRecord? _selectedReviewDocument;
    [ObservableProperty] private DocumentRecord? _selectedWarrantyDocument;
    [ObservableProperty] private bool _isBusy;

    // Review Card editable fields (text form so empty/invalid values can be shown, not crash).
    [ObservableProperty] private string _reviewVendor = string.Empty;
    [ObservableProperty] private string _reviewDateText = string.Empty;
    [ObservableProperty] private string _reviewTotalText = string.Empty;
    [ObservableProperty] private string _reviewCurrency = "USD";
    [ObservableProperty] private string _reviewCategory = "Other";
    [ObservableProperty] private string _reviewDocType = "receipt";
    [ObservableProperty] private string _reviewBillingCycle = string.Empty;
    [ObservableProperty] private string _reviewSummary = string.Empty;
    [ObservableProperty] private string _reviewFlagsDisplay = string.Empty;
    [ObservableProperty] private bool _hasReviewFlags;
    [ObservableProperty] private string _warrantyInfoText = string.Empty;

    // Recurring editor (Sprint 3). EditingRecurringId == 0 means "new item draft".
    [ObservableProperty] private RecurringItem? _selectedRecurringItem;
    [ObservableProperty] private string _recurringSummaryText = string.Empty;
    [ObservableProperty] private long _editingRecurringId;
    [ObservableProperty] private string _recTitle = string.Empty;
    [ObservableProperty] private string _recVendor = string.Empty;
    [ObservableProperty] private string _recKind = RecurringItem.KindBill;
    [ObservableProperty] private string _recAmountText = string.Empty;
    [ObservableProperty] private string _recCadenceText = "30";
    [ObservableProperty] private string _recNextDueText = string.Empty;
    [ObservableProperty] private bool _recAutoRenew = true;
    [ObservableProperty] private string _recNotes = string.Empty;
    [ObservableProperty] private string _recDueInfoText = string.Empty;

    public ObservableCollection<DocumentRecord> Documents { get; } = [];
    public ObservableCollection<DocumentRecord> ReviewDocuments { get; } = [];
    public ObservableCollection<DocumentRecord> Warranties { get; } = [];
    public ObservableCollection<RecurringItem> RecurringItems { get; } = [];
    public string[] RecKindOptions => [RecurringItem.KindSubscription, RecurringItem.KindBill, RecurringItem.KindChore];

    public string[] CategoryOptions => EnrichmentMerger.Categories;
    public string[] DocTypeOptions => EnrichmentMerger.DocTypes;
    public string[] BillingCycleOptions => ["", .. EnrichmentMerger.BillingCycles];

    public string VaultPathDisplay => paths.Root;
    public string InboxPathDisplay => paths.InboxDir;

    private DispatcherTimer? _enrichmentTimer;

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
            enrichment.TriggerBackgroundDrain();
            StartEnrichmentTimer();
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

    private void StartEnrichmentTimer()
    {
        _enrichmentTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _enrichmentTimer.Tick += async (_, _) =>
        {
            try
            {
                var enriched = await enrichment.ProcessPendingAsync();
                if (enriched > 0)
                    await ReloadAsync($"AI enrichment updated {enriched} document(s) — check the Review tab.");
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Timer enrichment drain failed");
            }
        };
        _enrichmentTimer.Start();
    }

    [RelayCommand]
    private async Task SearchAsync() =>
        await ReloadAsync(string.IsNullOrWhiteSpace(SearchText)
            ? "Showing all documents."
            : $"Search results for “{SearchText}”.");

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
    private void OpenVaultFolder() =>
        TryOpen(paths.Root, "vault folder");

    [RelayCommand]
    private void OpenSelectedFile() => OpenDocumentFile(SelectedDocument);

    [RelayCommand]
    private void OpenSelectedWarrantyFile() => OpenDocumentFile(SelectedWarrantyDocument);

    [RelayCommand]
    private void OpenReviewFile() => OpenDocumentFile(SelectedReviewDocument);

    private void OpenDocumentFile(DocumentRecord? doc)
    {
        if (doc is null) { StatusMessage = "Select a document first."; return; }
        TryOpen(paths.AbsolutePath(doc.RelativePath), "file");
    }

    private void TryOpen(string path, string what)
    {
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path)) { StatusMessage = $"Not found: {path}"; return; }
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { StatusMessage = $"Couldn't open {what}: {ex.Message}"; }
    }

    // ── Review Card ────────────────────────────────────────────────────────

    partial void OnSelectedReviewDocumentChanged(DocumentRecord? value)
    {
        if (value is null)
        {
            ReviewVendor = string.Empty;
            ReviewDateText = string.Empty;
            ReviewTotalText = string.Empty;
            ReviewCurrency = "USD";
            ReviewCategory = "Other";
            ReviewDocType = "receipt";
            ReviewBillingCycle = string.Empty;
            ReviewSummary = string.Empty;
            ReviewFlagsDisplay = string.Empty;
            HasReviewFlags = false;
            return;
        }

        ReviewVendor = value.Vendor;
        ReviewDateText = value.PurchaseDate == default
            ? string.Empty
            : value.PurchaseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ReviewTotalText = value.TotalAmount?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
        ReviewCurrency = value.Currency;
        ReviewCategory = value.Category ?? "Other";
        ReviewDocType = value.DocType ?? "receipt";
        ReviewBillingCycle = value.BillingCycle ?? string.Empty;
        ReviewSummary = value.ItemsSummary ?? string.Empty;

        var flags = EnrichmentMerger.SplitFlags(value.ReviewFlags);
        HasReviewFlags = flags.Length > 0;
        ReviewFlagsDisplay = string.Join("  •  ", flags.Select(HumanizeFlag));
    }

    private static string HumanizeFlag(string flag) => flag switch
    {
        EnrichmentMerger.FlagTotalMismatch => "Total mismatch — the LLM disagreed with the receipt text; the receipt value was kept. Please confirm.",
        EnrichmentMerger.FlagDateMismatch => "Date mismatch — the LLM disagreed with the receipt text; the receipt date was kept. Please confirm.",
        EnrichmentMerger.FlagTotalUnverified => "Total accepted from the LLM only (no receipt-text total found). Please confirm.",
        EnrichmentMerger.FlagDateUnverified => "Date accepted from the LLM only. Please confirm.",
        "total_missing" => "No total found in the receipt text yet.",
        "date_missing" => "No date found in the receipt text (file date used).",
        _ => flag.Replace('_', ' '),
    };

    partial void OnSelectedWarrantyDocumentChanged(DocumentRecord? value)
    {
        if (value?.WarrantyExpires is not { } expiry)
        {
            WarrantyInfoText = string.Empty;
            return;
        }
        var days = expiry.DayNumber - DateOnly.FromDateTime(DateTime.Today).DayNumber;
        WarrantyInfoText = days == 0
            ? $"Warranty expires TODAY ({expiry:yyyy-MM-dd})."
            : $"Warranty expires {expiry:yyyy-MM-dd} — {days} day(s) remaining.";
    }

    [RelayCommand]
    private async Task SaveReviewAsync()
    {
        if (SelectedReviewDocument is null) { StatusMessage = "Select a document in the Review tab first."; return; }
        if (string.IsNullOrWhiteSpace(ReviewVendor)) { StatusMessage = "Vendor can't be blank — type the merchant name."; return; }
        if (!DateOnly.TryParseExact(ReviewDateText.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            StatusMessage = "Date must be YYYY-MM-DD (e.g. 2026-12-15)."; return;
        }

        decimal? total = null;
        var totalText = ReviewTotalText.Trim().TrimStart('$').Replace(",", string.Empty);
        if (totalText.Length > 0)
        {
            if (!decimal.TryParse(totalText, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
            {
                StatusMessage = "Total must be a number like 42.50 (or blank)."; return;
            }
            total = parsed;
        }

        var current = SelectedReviewDocument;
        var update = new DocumentFieldUpdate(
            Vendor: ReviewVendor.Trim(),
            PurchaseDate: date,
            TotalAmount: total,
            Currency: string.IsNullOrWhiteSpace(ReviewCurrency) ? "USD" : ReviewCurrency.Trim().ToUpperInvariant(),
            Category: ReviewCategory,
            DocType: ReviewDocType,
            BillingCycle: string.IsNullOrWhiteSpace(ReviewBillingCycle) ? null : ReviewBillingCycle,
            WarrantyExpires: current.WarrantyExpires,
            ReturnExpires: current.ReturnExpires,
            ItemsSummary: string.IsNullOrWhiteSpace(ReviewSummary) ? current.ItemsSummary : ReviewSummary.Trim(),
            NeedsReview: false,
            ReviewFlags: null);

        IsBusy = true;
        try
        {
            await Task.Run(() => store.UpdateDocumentFields(current.Id, update));
            // Sprint 3: a confirmed subscription/bill now feeds the recurring engine too.
            var savedDoc = await Task.Run(() => store.GetById(current.Id));
            var applied = savedDoc is null ? null : recurring.ApplyDocument(savedDoc);
            StatusMessage = $"Review confirmed for {update.Vendor}." +
                            (applied is null ? string.Empty : " " + applied.Message);
            await ReloadAsync();
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void SkipReview()
    {
        if (ReviewDocuments.Count == 0) return;
        if (SelectedReviewDocument is null) { SelectedReviewDocument = ReviewDocuments[0]; return; }
        var index = ReviewDocuments.IndexOf(SelectedReviewDocument);
        SelectedReviewDocument = ReviewDocuments[(index + 1) % ReviewDocuments.Count];
    }

    // ── Recurring editor ───────────────────────────────────────────────────

    partial void OnSelectedRecurringItemChanged(RecurringItem? value) => LoadRecurringEditor(value);

    private void LoadRecurringEditor(RecurringItem? item)
    {
        if (item is null)
        {
            EditingRecurringId = 0;
            RecTitle = string.Empty;
            RecVendor = string.Empty;
            RecKind = RecurringItem.KindBill;
            RecAmountText = string.Empty;
            RecCadenceText = "30";
            RecNextDueText = DateOnly.FromDateTime(DateTime.Today).AddDays(30)
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            RecAutoRenew = true;
            RecNotes = string.Empty;
            RecDueInfoText = string.Empty;
            return;
        }

        EditingRecurringId = item.Id;
        RecTitle = item.Title;
        RecVendor = item.Vendor ?? string.Empty;
        RecKind = item.Kind;
        RecAmountText = item.Amount?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
        RecCadenceText = item.CadenceDays.ToString(CultureInfo.InvariantCulture);
        RecNextDueText = item.NextDueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        RecAutoRenew = item.AutoRenew;
        RecNotes = item.Notes ?? string.Empty;

        var today = DateOnly.FromDateTime(DateTime.Today);
        var days = item.NextDueDate.DayNumber - today.DayNumber;
        RecDueInfoText = days < 0
            ? $"Overdue by {-days} day(s) — due {item.NextDueDate:yyyy-MM-dd}."
            : days == 0
                ? "Due TODAY."
                : $"Due in {days} day(s) — {item.NextDueDate:yyyy-MM-dd}.";
    }

    [RelayCommand]
    private void NewRecurring()
    {
        SelectedRecurringItem = null;
        EditingRecurringId = 0;
        LoadRecurringEditor(null); // force defaults even if selection was already null
        RecDueInfoText = "New recurring item — fill in the form and Save.";
        StatusMessage = "Creating a new recurring item…";
    }

    [RelayCommand]
    private async Task SaveRecurringAsync()
    {
        if (string.IsNullOrWhiteSpace(RecTitle)) { StatusMessage = "Title can't be blank."; return; }
        if (!int.TryParse(RecCadenceText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cadence) || cadence <= 0)
        {
            StatusMessage = "Cadence must be a positive number of days (e.g. 30, 90, 365)."; return;
        }
        if (!DateOnly.TryParseExact(RecNextDueText.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var nextDue))
        {
            StatusMessage = "Next due date must be YYYY-MM-DD."; return;
        }

        decimal? amount = null;
        var amountText = RecAmountText.Trim().TrimStart('$').Replace(",", string.Empty);
        if (amountText.Length > 0)
        {
            if (!decimal.TryParse(amountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
            {
                StatusMessage = "Amount must be a number like 12.99 (or blank for chores)."; return;
            }
            amount = parsed;
        }

        var existing = EditingRecurringId != 0
            ? await Task.Run(() => store.GetRecurringById(EditingRecurringId))
            : null;

        var item = existing ?? new RecurringItem();
        item.Title = RecTitle.Trim();
        item.Vendor = string.IsNullOrWhiteSpace(RecVendor) ? null : RecVendor.Trim();
        item.Kind = RecKind;
        item.Amount = amount;
        item.CadenceDays = cadence;
        item.NextDueDate = nextDue;
        item.AutoRenew = RecAutoRenew;
        item.Notes = string.IsNullOrWhiteSpace(RecNotes) ? null : RecNotes.Trim();

        IsBusy = true;
        try
        {
            long savedId;
            if (existing is null)
                savedId = await Task.Run(() => store.InsertRecurring(item));
            else
            {
                await Task.Run(() => store.UpdateRecurring(item));
                savedId = item.Id;
            }

            EditingRecurringId = savedId;
            StatusMessage = $"Saved recurring item '{item.Title}'.";
            await ReloadAsync();
            SelectedRecurringItem = RecurringItems.FirstOrDefault(r => r.Id == savedId);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task CompleteRecurringAsync()
    {
        if (EditingRecurringId == 0 || SelectedRecurringItem is null)
        {
            StatusMessage = "Select a recurring item first (or Save a new one)."; return;
        }

        var id = EditingRecurringId;
        var title = SelectedRecurringItem.Title;
        IsBusy = true;
        try
        {
            var ok = await Task.Run(() => recurring.CompleteRecurring(id, DateOnly.FromDateTime(DateTime.Today)));
            StatusMessage = ok ? $"Marked '{title}' done/paid today — next due advanced." : "Recurring item no longer exists.";
            await ReloadAsync();
            SelectedRecurringItem = RecurringItems.FirstOrDefault(r => r.Id == id);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task DeleteRecurringAsync()
    {
        if (EditingRecurringId == 0 || SelectedRecurringItem is null)
        {
            StatusMessage = "Select a recurring item first."; return;
        }

        var id = EditingRecurringId;
        var title = SelectedRecurringItem.Title;
        var answer = System.Windows.MessageBox.Show(
            $"Delete recurring item '{title}'? Its matched-payment history will also be removed.",
            "Receipt Vault", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
        if (answer != System.Windows.MessageBoxResult.Yes) return;

        IsBusy = true;
        try
        {
            await Task.Run(() => store.DeleteRecurring(id));
            StatusMessage = $"Deleted recurring item '{title}'.";
            await ReloadAsync();
            SelectedRecurringItem = null;
            EditingRecurringId = 0;
            LoadRecurringEditor(null);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task OpenRecurringDocumentAsync()
    {
        if (SelectedRecurringItem?.LastDocumentId is not { } docId)
        {
            StatusMessage = "No matched receipt for this item yet."; return;
        }
        var doc = await Task.Run(() => store.GetById(docId));
        OpenDocumentFile(doc);
    }

    // ── Loading ────────────────────────────────────────────────────────────

    private async Task ReloadAsync(string? status = null)
    {
        IsBusy = true;
        try
        {
            var selectedId = SelectedDocument?.Id;
            var reviewId = SelectedReviewDocument?.Id;
            var warrantyId = SelectedWarrantyDocument?.Id;
            var recId = SelectedRecurringItem?.Id;
            var reviewSelectionObject = SelectedReviewDocument;

            var docs = await Task.Run(() => string.IsNullOrWhiteSpace(SearchText)
                ? store.GetAll()
                : store.Search(SearchText));
            var review = await Task.Run(() => store.GetReviewQueue());
            var warranties = await Task.Run(() => store.GetActiveWarranties(DateOnly.FromDateTime(DateTime.Today)));
            var recurringItems = await Task.Run(() => store.GetAllRecurring());
            var total = await Task.Run(store.Count);

            Documents.Clear();
            foreach (var doc in docs) Documents.Add(doc);
            DocumentCount = total;

            ReviewDocuments.Clear();
            foreach (var doc in review) ReviewDocuments.Add(doc);
            ReviewCount = review.Count;

            Warranties.Clear();
            foreach (var doc in warranties) Warranties.Add(doc);
            WarrantyCount = warranties.Count;

            var recurringWasEmpty = RecurringItems.Count == 0;
            RecurringItems.Clear();
            foreach (var item in recurringItems) RecurringItems.Add(item);

            var today = DateOnly.FromDateTime(DateTime.Today);
            var overdue = recurringItems.Count(i => i.NextDueDate < today);
            var dueSoon = recurringItems.Count(i =>
                i.NextDueDate >= today && i.NextDueDate <= today.AddDays(7));
            RecurringSummaryText =
                $"{recurringItems.Count} recurring item(s) • {overdue} overdue • {dueSoon} due within 7 days";

            if (selectedId is { } sid)
                SelectedDocument = Documents.FirstOrDefault(d => d.Id == sid);

            if (warrantyId is { } wid)
                SelectedWarrantyDocument = Warranties.FirstOrDefault(d => d.Id == wid);

            // Don't clobber in-progress Review Card edits on background reloads:
            // keep the same selection object while it's still queued; otherwise move to the next item.
            if (reviewId is { } rid && ReviewDocuments.Any(d => d.Id == rid))
            {
                if (!ReferenceEquals(SelectedReviewDocument, reviewSelectionObject))
                    SelectedReviewDocument = reviewSelectionObject;
            }
            else
            {
                var next = ReviewDocuments.FirstOrDefault();
                if (!ReferenceEquals(SelectedReviewDocument, next))
                    SelectedReviewDocument = next;
            }

            // Recurring selection: keep the same object while it still exists (don't clobber
            // in-progress edits on background reloads); auto-select only on first load.
            if (recId is { } rid2 && RecurringItems.Any(r => r.Id == rid2))
            {
                // keep current SelectedRecurringItem reference as-is
            }
            else if (recurringWasEmpty && SelectedRecurringItem is null && RecurringItems.Count > 0)
            {
                SelectedRecurringItem = RecurringItems[0];
            }
            else if (recId is not null && RecurringItems.All(r => r.Id != recId))
            {
                SelectedRecurringItem = RecurringItems.FirstOrDefault();
            }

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
            StatusMessage = result.Status == IngestionStatus.Filed
                ? result.Message + " — AI enrichment queued."
                : result.Message;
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
