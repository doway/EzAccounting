using Avalonia.Controls;
using Avalonia.Interactivity;

namespace EzAccounting.Desktop;

public partial class BackupView : UserControl
{
    public BackupView() => InitializeComponent();

    private async void OnChooseFolderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BackupViewModel viewModel && await this.PickFolderAsync("選擇備份位置") is { } folder)
        {
            await viewModel.ChooseFolderAsync(folder);
        }
    }
}
