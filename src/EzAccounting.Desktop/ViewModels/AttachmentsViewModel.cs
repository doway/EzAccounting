using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>一張憑證的附件。憑證頁可以增減，傳票頁只能開啟。</summary>
public sealed partial class AttachmentsViewModel : ObservableObject
{
    private readonly Workspace _workspace;
    private readonly string _documentId;

    public AttachmentsViewModel(Workspace workspace, string documentId, bool canChange)
    {
        _workspace = workspace;
        _documentId = documentId;
        CanChange = canChange;
        Reload();
    }

    public bool CanChange { get; }

    public ObservableCollection<AttachmentItem> Items { get; } = [];

    /// <summary>無法加入或開啟時的說明。</summary>
    [ObservableProperty]
    public partial string? Error { get; set; }

    public void Add(IEnumerable<string> paths)
    {
        Error = null;
        foreach (var path in paths)
        {
            try
            {
                _workspace.Documents.AddAttachment(_documentId, path);
            }
            catch (UserErrorException exception)
            {
                Error = $"{Path.GetFileName(path)}：{exception.Message}";
            }
        }

        Reload();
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
    }

    private void Reload()
    {
        Items.Clear();
        foreach (var item in _workspace.Documents.Get(_documentId).Attachments)
        {
            Items.Add(item);
        }
    }
}
