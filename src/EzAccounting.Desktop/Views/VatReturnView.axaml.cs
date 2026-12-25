using Avalonia.Controls;
using Avalonia.Interactivity;

namespace EzAccounting.Desktop;

public partial class VatReturnView : UserControl
{
    public VatReturnView() => InitializeComponent();

    private async void OnGenerateClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is VatReturnViewModel viewModel && await this.PickFolderAsync("選擇存放申報檔的資料夾") is { } folder)
        {
            viewModel.Generate(folder);
        }
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is VatReturnViewModel viewModel && await this.PickFolderAsync("選擇存放申報檔的資料夾") is { } folder)
        {
            viewModel.Export(folder);
        }
    }
}
