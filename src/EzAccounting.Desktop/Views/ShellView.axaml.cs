using Avalonia.Controls;
using Avalonia.Interactivity;

namespace EzAccounting.Desktop;

public partial class ShellView : UserControl
{
    public ShellView() => InitializeComponent();

    private void OnAboutClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            AboutWindow.Open(window);
        }
    }
}
