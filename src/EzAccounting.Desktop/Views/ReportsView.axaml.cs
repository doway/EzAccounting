using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace EzAccounting.Desktop;

public partial class ReportsView : UserControl
{
    public ReportsView() => InitializeComponent();

    public static IMultiValueConverter Widest { get; } = new FuncMultiValueConverter<double, double>(values => values.Max());

    private void OnRowTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is ReportsViewModel viewModel && (e.Source as Control)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is ReportLine line)
        {
            viewModel.Open(line);
        }
    }

    private void OnRowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is ReportsViewModel { SelectedLine: { } line } viewModel)
        {
            e.Handled = true;
            viewModel.Open(line);
        }
    }

    private async void OnPdfClick(object? sender, RoutedEventArgs e) => await ExportAsync("PDF 文件", "pdf");

    private async void OnCsvClick(object? sender, RoutedEventArgs e) => await ExportAsync("CSV 試算表", "csv");

    private async Task ExportAsync(string typeName, string extension)
    {
        if (DataContext is ReportsViewModel { Report: { } report } viewModel
            && await this.PickSaveFileAsync($"匯出{report.Title}", typeName, extension, $"{report.FileName}.{extension}") is { } path)
        {
            viewModel.Export(path, extension == "pdf");
        }
    }
}
