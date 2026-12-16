using System.IO;
using System.Windows;
using Microsoft.Extensions.Logging;
using ReceiptVault.Ai;
using ReceiptVault.Core;
using ReceiptVault.Core.Models;
using ReceiptVault.Core.Services;
using ReceiptVault.Email;
using ReceiptVault.Extraction;
using ReceiptVault.Ingestion;
using ReceiptVault.Services;
using ReceiptVault.Store;
using ReceiptVault.ViewModels;
using ReceiptVault.Views;
using Serilog;

namespace ReceiptVault;

/// <summary>
/// Composition root: wires Core/Store/Extraction/Ingestion into the WPF shell.
/// Single-file publish target — <c>dotnet publish -r win-x64 --self-contained -p:PublishSingleFile=true</c>.
/// </summary>
public partial class App : Application
{
    private InboxWatcherService? _watcher;
    private InboxProcessor? _processor;
    private EnrichmentProcessor? _enrichment;
    private WebView2HtmlPdfRenderer? _htmlRenderer;
    private ImapSyncService? _imapSync;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // The first-run wizard closes before MainWindow exists — don't let WPF's
        // OnMainWindowClose shutdown kill the app at that point (Sprint 7 smoke).
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // OCR Grabber handoff: `ReceiptVault.exe --add <file> [--add <file>…] [--inbox <dir>]`
        // copies files into the watched Inbox and exits — safe alongside a running instance.
        if (e.Args.Any(a => a.Equals("--help", StringComparison.OrdinalIgnoreCase) || a.Equals("-h", StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(
                "Usage:\n  ReceiptVault.exe                      open the app\n" +
                "  ReceiptVault.exe --add <file>               copy a receipt file into the vault Inbox\n" +
                "  ReceiptVault.exe --add <file> --inbox <dir> copy into a custom inbox folder",
                "Receipt Vault", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        var appSettingsStore = AppSettingsStore.CreateDefault();
        var appSettings = appSettingsStore.Load();
        var defaultPaths = new VaultPaths();
        var configuredPaths = new VaultPaths(
            string.IsNullOrWhiteSpace(appSettings.VaultRoot) ? null : appSettings.VaultRoot);
        ThemeService.Apply(appSettings.DarkTheme);

        if (InboxHandoff.TryParseAddArgs(e.Args, configuredPaths.InboxDir, out var handoffFiles, out var handoffInbox))
        {
            try
            {
                if (handoffFiles.Count == 0)
                    throw new ArgumentException("Usage: ReceiptVault.exe --add <file> [--add <file>…] [--inbox <dir>]");
                foreach (var file in handoffFiles)
                    InboxHandoff.CopyToInbox(file, handoffInbox);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not add file(s) to the vault Inbox:\n{ex.Message}",
                    "Receipt Vault", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(2);
            }
            return;
        }

        var logDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ReceiptVault", "logs");
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(logDir, "receiptvault-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        try
        {
            using var factory = LoggerFactory.Create(builder => builder.AddSerilog(Log.Logger, dispose: false));

            // Local AI (optional): if Ollama is down, enrichment simply queues for the next drain.
            var ollamaOptions = new OllamaOptions(
                BaseUrl: Environment.GetEnvironmentVariable("RECEIPTVAULT_OLLAMA_URL") ?? "http://localhost:11434",
                Model: Environment.GetEnvironmentVariable("RECEIPTVAULT_OLLAMA_MODEL") ?? "llama3.1:8b");
            var credentials = new WindowsCredentialStore();
            var mailClient = new MailKitImapClient(factory.CreateLogger<MailKitImapClient>());

            // Sprint 7 first-run wizard: once only (no saved vault root and no existing vault.db).
            var paths = configuredPaths;
            FirstRunImapSetup? wizardImap = null;
            var isFirstRun = appSettings.VaultRoot is null &&
                             !File.Exists(Path.Combine(defaultPaths.Root, "vault.db"));
            if (isFirstRun)
            {
                var wizard = new FirstRunWindow(defaultPaths.Root, ollamaOptions, mailClient);
                var accepted = wizard.ShowDialog() == true;
                var chosenRoot = accepted && !string.IsNullOrWhiteSpace(wizard.VaultRoot)
                    ? wizard.VaultRoot
                    : defaultPaths.Root;
                paths = new VaultPaths(chosenRoot);
                appSettings = appSettings with { VaultRoot = paths.Root };
                appSettingsStore.Save(appSettings);
                wizardImap = accepted ? wizard.ImapSetup : null;
            }

            var store = new SqliteDocumentStore(paths, factory.CreateLogger<SqliteDocumentStore>());

            if (wizardImap is not null)
            {
                store.Initialize();
                var source = new EmailSourceRecord
                {
                    AccountLabel = wizardImap.Username,
                    ImapHost = wizardImap.Host,
                    ImapPort = wizardImap.Port,
                    Username = wizardImap.Username,
                    FolderName = wizardImap.Folder,
                };
                store.InsertEmailSource(source);
                credentials.Save(
                    CredentialTargets.ForImap(wizardImap.Host, wizardImap.Port, wizardImap.Username),
                    wizardImap.Username, wizardImap.Password);
            }

            var ai = new OllamaClient(ollamaOptions, factory.CreateLogger<OllamaClient>());
            var recurring = new RecurringProcessor(store, factory.CreateLogger<RecurringProcessor>());
            _enrichment = new EnrichmentProcessor(store, ai, factory.CreateLogger<EnrichmentProcessor>(), recurring);

            var extraction = new TextExtractionService(factory.CreateLogger<TextExtractionService>());
            _htmlRenderer = new WebView2HtmlPdfRenderer(factory.CreateLogger<WebView2HtmlPdfRenderer>());
            var email = new EmailIngestionService(paths: paths, store: store, renderer: _htmlRenderer,
                logger: factory.CreateLogger<EmailIngestionService>());
            _processor = new InboxProcessor(paths, store, extraction, factory.CreateLogger<InboxProcessor>(), _enrichment, email);
            _imapSync = new ImapSyncService(store, credentials, mailClient, paths,
                (path, ct) => _processor.ProcessAsync(path, ct), factory.CreateLogger<ImapSyncService>());
            var mboxPoller = new MboxPollService(paths,
                (path, ct) => _processor.ProcessAsync(path, ct), factory.CreateLogger<MboxPollService>());
            _watcher = new InboxWatcherService(paths, _processor, factory.CreateLogger<InboxWatcherService>());
            var viewModel = new MainViewModel(paths, store, _watcher, _enrichment, recurring,
                _imapSync, credentials, mboxPoller, appSettingsStore, factory.CreateLogger<MainViewModel>());

            var window = new MainWindow(viewModel);
            MainWindow = window;
            window.Show();
            ShutdownMode = ShutdownMode.OnMainWindowClose;
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Receipt Vault failed to start");
            MessageBox.Show($"Receipt Vault could not start.\n\n{ex.Message}\n\nSee logs in %LOCALAPPDATA%\\ReceiptVault\\logs.",
                "Receipt Vault", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _watcher?.Dispose();
        _processor?.Dispose();
        _enrichment?.Dispose();
        _htmlRenderer?.Dispose();
        _imapSync?.Dispose();
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
