using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using ReceiptVault.Ai;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Models;
using ReceiptVault.Services;

namespace ReceiptVault.Views;

/// <summary>IMAP details collected by the wizard (password moves to Credential Manager in App startup).</summary>
public sealed record FirstRunImapSetup(string Host, int Port, string Username, string Password, string Folder);

/// <summary>
/// Sprint 7 first-run wizard: vault location, Ollama detection, optional IMAP setup.
/// Shown once (no saved vault root + no existing vault.db). Continue/Skip both dismiss
/// permanently — the Email sync tab can change everything later.
/// </summary>
public partial class FirstRunWindow : Window
{
    private readonly OllamaOptions _ollamaOptions;
    private readonly IImapMailClient _imapClient;
    private string? _testedFingerprint;

    public FirstRunWindow(string defaultVaultPath, OllamaOptions ollamaOptions, IImapMailClient imapClient)
    {
        InitializeComponent();
        _ollamaOptions = ollamaOptions;
        _imapClient = imapClient;
        VaultPathTextBox.Text = defaultVaultPath;
        Loaded += async (_, _) => OllamaStatusText.Text = await OllamaProbe.CheckAsync(_ollamaOptions);
    }

    public string VaultRoot => VaultPathTextBox.Text.Trim();
    public FirstRunImapSetup? ImapSetup { get; private set; }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose your Receipt Vault folder" };
        if (dialog.ShowDialog(this) == true)
            VaultPathTextBox.Text = dialog.FolderName;
    }

    private void ImapEnable_Changed(object sender, RoutedEventArgs e) =>
        ImapPanel.Visibility = ImapEnableCheckBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    private string CurrentFingerprint() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{ImapHostTextBox.Text}|{ImapPortTextBox.Text}|{ImapUsernameTextBox.Text}|{ImapPasswordBox.Password}")));

    private bool TryReadImapForm(out ImapConnectionSettings settings, out string folder)
    {
        settings = null!;
        folder = ImapFolderCombo.Text.Trim();
        if (string.IsNullOrWhiteSpace(ImapHostTextBox.Text) ||
            !int.TryParse(ImapPortTextBox.Text.Trim(), out var port) || port is < 1 or > 65535 ||
            string.IsNullOrWhiteSpace(ImapUsernameTextBox.Text) ||
            ImapPasswordBox.Password.Length == 0 ||
            folder.Length == 0)
        {
            MessageBox.Show(this, "Fill in IMAP server, port, username, app password and folder — or uncheck IMAP setup.",
                "Receipt Vault", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        settings = new ImapConnectionSettings(
            ImapHostTextBox.Text.Trim(), port, ImapUsernameTextBox.Text.Trim(), ImapPasswordBox.Password, UseSsl: port == 993);
        return true;
    }

    private async void TestImap_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadImapForm(out var settings, out _)) return;
        try
        {
            var folders = await _imapClient.ListFoldersAsync(settings);
            ImapFolderCombo.Items.Clear();
            foreach (var folder in folders) ImapFolderCombo.Items.Add(folder);
            if (folders.Contains("Receipts")) ImapFolderCombo.Text = "Receipts";
            _testedFingerprint = CurrentFingerprint();
            MessageBox.Show(this, $"Connected — {folders.Count} folder(s) listed.", "Receipt Vault",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _testedFingerprint = null;
            MessageBox.Show(this, $"IMAP test failed: {ex.Message}\n\nCheck the server, username and app password (Help tab has the Gmail/Outlook steps).",
                "Receipt Vault", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Continue_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(VaultRoot))
        {
            MessageBox.Show(this, "Choose a vault folder (or keep the default).", "Receipt Vault",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (ImapEnableCheckBox.IsChecked == true)
        {
            if (!TryReadImapForm(out var settings, out var folder)) return;
            if (_testedFingerprint != CurrentFingerprint())
            {
                MessageBox.Show(this, "Run Test connection first so we know these IMAP details work.",
                    "Receipt Vault", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ImapSetup = new FirstRunImapSetup(settings.Host, settings.Port, settings.Username, settings.Password, folder);
        }

        DialogResult = true;
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
