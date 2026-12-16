using System.Windows;
using System.Windows.Controls;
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
    }

    // PasswordBox has no bindable Password in MVVM — copy into the view model on change (never persisted by WPF).
    private void ImapPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox box)
            _viewModel.ImapPassword = box.Password;
    }

    private async void SaveImapSource_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.SaveImapSourceCommand.ExecuteAsync(null);
        ImapPasswordBox.Password = string.Empty; // credential now lives in Credential Manager only
    }
}
