using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>憑證的附件，或某一期營業稅的收執聯。</summary>
public sealed partial class AttachmentsViewModel : ObservableObject
{
    private readonly Workspace _workspace;
    private readonly Func<IReadOnlyList<AttachmentItem>> _list;
    private readonly Action<string> _add;

    private AttachmentsViewModel(Workspace workspace, Func<IReadOnlyList<AttachmentItem>> list, Action<string> add)
    {
        (_workspace, _list, _add) = (workspace, list, add);
        Reload();
    }

    /// <param name="canChange">憑證頁可以增減，傳票頁只能開啟。</param>
    public static AttachmentsViewModel ForDocument(Workspace workspace, string documentId, bool canChange) =>
        new(workspace, () => workspace.Documents.Get(documentId).Attachments, path => workspace.Documents.AddAttachment(documentId, path))
        {
            CanChange = canChange,
            Title = "附件",
            Hint = "附上檔案是方便查閱，紙本憑證仍要保存至少 5 年，銷毀前須經國稅局核准。",
            PickerTitle = "選擇憑證的 PDF 或照片",
        };

    /// <param name="taskId">營業稅的一期。</param>
    public static AttachmentsViewModel ForFiling(Workspace workspace, string taskId) =>
        new(workspace, () => workspace.Tasks.Get(taskId).Receipts, path => workspace.Tasks.AddReceipt(taskId, path))
        {
            CanChange = true,
            Title = "收執聯與繳款證明",
            Hint = "附上檔案是方便查閱，紙本的繳款證明仍要另外保存。",
            PickerTitle = "選擇收執聯或繳款證明",
        };

    public required string Title { get; init; }

    public required string Hint { get; init; }

    public required string PickerTitle { get; init; }

    public required bool CanChange { get; init; }

    public ObservableCollection<AttachmentItem> Items { get; } = [];

    /// <summary>無法加入或開啟時的說明。</summary>
    [ObservableProperty]
    public partial string? Error { get; set; }

    /// <summary>加入或移除之後。</summary>
    public event Action? Changed;

    public void Add(IEnumerable<string> paths)
    {
        Error = null;
        foreach (var path in paths)
        {
            try
            {
                _add(path);
            }
            catch (UserErrorException exception)
            {
                Error = $"{Path.GetFileName(path)}：{exception.Message}";
            }
        }

        Reload();
        Changed?.Invoke();
    }

    /// <returns>可以開啟的檔案；檔案不見或內容改變時為 null，並設定 <see cref="Error"/>。</returns>
    public string? FindFile(AttachmentItem item)
    {
        Error = null;
        try
        {
            return _workspace.Documents.GetAttachmentPath(item.Id);
        }
        catch (UserErrorException exception)
        {
            Error = exception.Message;
            return null;
        }
    }

    [RelayCommand]
    private void Remove(AttachmentItem item)
    {
        Error = null;
        try
        {
            _workspace.Documents.RemoveAttachment(item.Id);
        }
        catch (UserErrorException exception)
        {
            Error = exception.Message;
        }

        Reload();
        Changed?.Invoke();
    }

    private void Reload()
    {
        Items.Clear();
        foreach (var item in _list())
        {
            Items.Add(item);
        }
    }
}
