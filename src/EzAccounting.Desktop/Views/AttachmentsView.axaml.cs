using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

public partial class AttachmentsView : UserControl
{
    public AttachmentsView() => InitializeComponent();

    private async void OnAddClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is AttachmentsViewModel viewModel)
        {
            var paths = await this.PickFilesAsync(
                viewModel.PickerTitle, "PDF 或圖片", [.. DocumentService.AttachmentExtensions.Select(extension => $"*.{extension}")], allowMultiple: true);
            if (paths.Count > 0)
            {
                viewModel.Add(paths);
            }
        }
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is AttachmentsViewModel viewModel && sender is Control { DataContext: AttachmentItem item }
            && viewModel.FindFile(item) is { } path
            && !(TopLevel.GetTopLevel(this) is { } window && await window.Launcher.LaunchFileInfoAsync(new FileInfo(path))))
        {
            viewModel.Error = "無法開啟這個檔案，請確認電腦上有可以開啟它的程式。";
        }
    }
}
