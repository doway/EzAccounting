using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace EzAccounting.Desktop;

/// <summary>系統的檔案與資料夾選擇視窗。</summary>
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

    /// <param name="extension">不含句點的副檔名。</param>
    /// <returns>要存檔的路徑；取消時為 null。</returns>
    public static async Task<string?> PickSaveFileAsync(this Control control, string title, string typeName, string extension, string suggestedName)
    {
        if (TopLevel.GetTopLevel(control) is not { } window)
        {
            return null;
        }

        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(typeName) { Patterns = ["*." + extension] }],
        });
        return file?.TryGetLocalPath();
    }

    /// <returns>選取的資料夾路徑；取消時為 null。</returns>
    public static async Task<string?> PickFolderAsync(this Control control, string title) =>
        TopLevel.GetTopLevel(control) is { } window
        && await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title }) is [var folder]
            ? folder.TryGetLocalPath()
            : null;
}
