using Avalonia.Controls;
using Avalonia.Interactivity;

namespace EzAccounting.Desktop;

public partial class DocumentsView : UserControl
{
    public DocumentsView() => InitializeComponent();

    private async void OnImportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DocumentsViewModel viewModel
            && await this.PickFilesAsync("選擇媒體申報檔", "媒體申報檔（.TXT）", ["*.txt"]) is [var path])
        {
            viewModel.PreviewImport(path);
        }
    }
}
