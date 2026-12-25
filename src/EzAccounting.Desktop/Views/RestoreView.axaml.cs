using Avalonia.Controls;
using Avalonia.Interactivity;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

public partial class RestoreView : UserControl
{
    public RestoreView() => InitializeComponent();

    private async void OnPickClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is RestoreViewModel viewModel
            && await this.PickFilesAsync("選擇備份檔", "EzAccounting 備份", BackupService.Patterns) is [var path])
        {
            await viewModel.SelectAsync(path);
        }
    }
}
