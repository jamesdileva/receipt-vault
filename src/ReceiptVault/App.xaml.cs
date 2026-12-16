using System.IO;
using System.Windows;
using Microsoft.Extensions.Logging;
using ReceiptVault.Ai;
using ReceiptVault.Core;
using ReceiptVault.Email;
using ReceiptVault.Extraction;
using ReceiptVault.Ingestion;
using ReceiptVault.Services;
using ReceiptVault.Store;
using ReceiptVault.ViewModels;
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

        var defaultInbox = new VaultPaths().InboxDir;
        if (ReceiptVault.Core.Services.InboxHandoff.TryParseAddArgs(e.Args, defaultInbox, out var handoffFiles, out var handoffInbox))
        {
            try
            {
                if (handoffFiles.Count == 0)
                    throw new ArgumentException("Usage: ReceiptVault.exe --add <file> [--add <file>…] [--inbox <dir>]");
                foreach (var file in handoffFiles)
                    ReceiptVault.Core.Services.InboxHandoff.CopyToInbox(file, handoffInbox);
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

            var paths = new VaultPaths();
            var store = new SqliteDocumentStore(paths, factory.CreateLogger<SqliteDocumentStore>());

            // Local AI (optional): if Ollama is down, enrichment simply queues for the next drain.
            var ollamaOptions = new OllamaOptions(
                BaseUrl: Environment.GetEnvironmentVariable("RECEIPTVAULT_OLLAMA_URL") ?? "http://localhost:11434",
                Model: Environment.GetEnvironmentVariable("RECEIPTVAULT_OLLAMA_MODEL") ?? "llama3.1:8b");
            var ai = new OllamaClient(ollamaOptions, factory.CreateLogger<OllamaClient>());
            var recurring = new RecurringProcessor(store, factory.CreateLogger<RecurringProcessor>());
            _enrichment = new EnrichmentProcessor(store, ai, factory.CreateLogger<EnrichmentProcessor>(), recurring);

            var extraction = new TextExtractionService(factory.CreateLogger<TextExtractionService>());
            _htmlRenderer = new WebView2HtmlPdfRenderer(factory.CreateLogger<WebView2HtmlPdfRenderer>());
            var email = new EmailIngestionService(paths: paths, store: store, renderer: _htmlRenderer,
                logger: factory.CreateLogger<EmailIngestionService>());
            _processor = new InboxProcessor(paths, store, extraction, factory.CreateLogger<InboxProcessor>(), _enrichment, email);
            var credentials = new WindowsCredentialStore();
            var mailClient = new MailKitImapClient(factory.CreateLogger<MailKitImapClient>());
            _imapSync = new ImapSyncService(store, credentials, mailClient, paths,
                (path, ct) => _processor.ProcessAsync(path, ct), factory.CreateLogger<ImapSyncService>());
            var mboxPoller = new MboxPollService(paths,
                (path, ct) => _processor.ProcessAsync(path, ct), factory.CreateLogger<MboxPollService>());
            _watcher = new InboxWatcherService(paths, _processor, factory.CreateLogger<InboxWatcherService>());
            var viewModel = new MainViewModel(paths, store, _watcher, _enrichment, recurring,
                _imapSync, credentials, mboxPoller, factory.CreateLogger<MainViewModel>());

            var window = new MainWindow(viewModel);
            MainWindow = window;
            window.Show();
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
