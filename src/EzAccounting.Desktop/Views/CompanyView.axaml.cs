using Avalonia.Controls;
using Avalonia.Interactivity;

namespace EzAccounting.Desktop;

public partial class CompanyView : UserControl
{
    public CompanyView() => InitializeComponent();

    private async void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is CompanyViewModel viewModel)
        {
            viewModel.FolderMessage = await this.OpenFolderAsync(viewModel.Data.Directory);
        }
    }
}
