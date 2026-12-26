using Avalonia.Controls;
using Avalonia.Interactivity;

namespace EzAccounting.Desktop;

public partial class PayPalView : UserControl
{
    public PayPalView() => InitializeComponent();

    private async void OnImportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PayPalViewModel viewModel && await this.PickFilesAsync("選擇 PayPal 的交易明細", "PayPal 明細（.CSV、.TAB）", ["*.csv", "*.tab", "*.txt"]) is [var path])
        {
            viewModel.PreviewImport(path);
        }
    }
}
