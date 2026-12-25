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
                "選擇憑證的 PDF 或照片", "PDF 或圖片", [.. DocumentService.AttachmentExtensions.Select(extension => $"*.{extension}")], allowMultiple: true);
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

internal static class FilePicker
{
    /// <param name="patterns">例如 <c>*.pdf</c>；大小寫都可以選。</param>
    /// <returns>選取的檔案路徑；取消時為空。</returns>
    public static async Task<IReadOnlyList<string>> PickFilesAsync(
        this Control control, string title, string typeName, IReadOnlyList<string> patterns, bool allowMultiple = false)
    {
        if (TopLevel.GetTopLevel(control) is not { } window)
        {
            return [];
        }

        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = allowMultiple,
            FileTypeFilter = [new FilePickerFileType(typeName) { Patterns = [.. patterns, .. patterns.Select(pattern => pattern.ToUpperInvariant())] }],
        });
        return [.. files.Select(file => file.TryGetLocalPath()).OfType<string>()];
    }
}
