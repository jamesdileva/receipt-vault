using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using ReceiptVault.ViewModels;

namespace ReceiptVault;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += async (_, _) => await _viewModel.InitializeAsync();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                SearchTextBox.Focus();
                SearchTextBox.SelectAll();
                e.Handled = true;
            }
        };
    }

    // PasswordBox has no bindable Password in MVVM — copy into the view model on change (never persisted by WPF).
    private void ImapPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox box)
            _viewModel.ImapPassword = box.Password;
    }

    private async void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export receipts to CSV",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"receiptvault-export-{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = _viewModel.VaultPathDisplay,
        };
        if (dialog.ShowDialog() == true)
            await _viewModel.ExportCsvAsync(dialog.FileName);
    }

    private async void ExportZip_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export receipts ZIP bundle",
            Filter = "ZIP archives (*.zip)|*.zip",
            FileName = $"receiptvault-export-{DateTime.Now:yyyyMMdd}.zip",
            InitialDirectory = _viewModel.VaultPathDisplay,
        };
        if (dialog.ShowDialog() == true)
            await _viewModel.ExportZipAsync(dialog.FileName);
    }

    private async void SaveImapSource_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.SaveImapSourceCommand.ExecuteAsync(null);
        ImapPasswordBox.Password = string.Empty; // credential now lives in Credential Manager only
    }
}
