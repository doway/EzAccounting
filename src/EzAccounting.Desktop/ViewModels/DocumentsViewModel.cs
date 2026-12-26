using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

public sealed partial class DocumentRow(DocumentListItem item) : ObservableObject
{
    public DocumentListItem Item { get; } = item;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    public partial int AttachmentCount { get; set; } = item.AttachmentCount;

    public string Heading => Item.Counterpart.Length > 0 ? Item.Counterpart : Item.Number.Length > 0 ? Item.Number : Item.TypeName;

    public string Amount => InputText.Of(Item.Total);

    public string Status => $"{Item.DirectionName}　{Item.StatusName}{(AttachmentCount > 0 ? $"　附件 {AttachmentCount}" : "")}";

    public double Opacity => Item.IsRemoved ? 0.5 : 1;
}

public sealed partial class DocumentsViewModel(Workspace workspace) : PageViewModel
{
    private static readonly Choice AllPeriods = new("", "全部期別");

    public override string Title => "憑證";

    public ObservableCollection<Choice> Periods { get; } = [];

    public ObservableCollection<DocumentRow> Items { get; } = [];

    [ObservableProperty]
    public partial Choice? SelectedPeriod { get; set; }

    [ObservableProperty]
    public partial DocumentRow? Selected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailVisible), nameof(IsSummaryVisible), nameof(CanEdit), nameof(CanPost), nameof(CanRemove), nameof(CanReopen), nameof(IsPaid), nameof(IsPosted), nameof(IsFiled), nameof(WarningText))]
    public partial DocumentDetail? Detail { get; private set; }

    [ObservableProperty]
    public partial AttachmentsViewModel? Attachments { get; private set; }

    /// <summary>正在新增或修改時才有值。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailVisible), nameof(IsSummaryVisible), nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(NewCommand))]
    public partial DocumentEditorViewModel? Editor { get; private set; }

    /// <summary>正在預覽匯入檔時才有值。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailVisible), nameof(IsSummaryVisible), nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(NewCommand))]
    public partial ImportViewModel? Import { get; private set; }

    /// <summary>輸入或預覽途中不能開始另一個動作，避免遺失內容。</summary>
    public bool IsIdle => Editor is null && Import is null;

    public bool IsDetailVisible => IsIdle && Detail is not null;

    public bool IsSummaryVisible => IsIdle && Detail is null;

    public bool CanEdit => Detail is { IsRemoved: false };

    public bool CanPost => Detail is { StatusName: "草稿" };

    public bool CanRemove => Detail is { IsRemoved: false, IsPosted: false, IsFiled: false };

    public bool CanReopen => Detail is { IsPosted: true, IsFiled: false, IsPaid: false };

    /// <summary>要先取消收款才能更正。</summary>
    public bool IsPaid => Detail is { IsPaid: true, IsFiled: false };

    public bool IsPosted => Detail is { IsPosted: true };

    public bool IsFiled => Detail is { IsFiled: true };

    public string? WarningText => Detail is { IsRemoved: false, Warnings.Count: > 0 } detail ? string.Join('\n', detail.Warnings) : null;

    public int UnclassifiedCount => Items.Count(row => row.Item.StatusName is "待分類" or "尚未入帳");

    public int DraftCount => Items.Count(row => row.Item.StatusName == "草稿");

    public string SummaryText => Items.Count == 0
        ? "還沒有憑證。按「匯入」選擇財政部平台下載的媒體申報檔（.TXT），或按「新增」輸入紙本發票與收據。"
        : UnclassifiedCount == 0 && DraftCount == 0 ? "這裡的憑證都已經入帳。"
        : $"還有 {UnclassifiedCount} 張待分類、{DraftCount} 張草稿。從左邊選一張查看內容。";

    public override void Refresh() => Try(() =>
    {
        var period = SelectedPeriod;
        Periods.Clear();
        Periods.Add(AllPeriods);
        foreach (var choice in workspace.Documents.ListPeriods())
        {
            Periods.Add(choice);
        }

        SelectedPeriod = Periods.FirstOrDefault(choice => choice.Code == period?.Code) ?? AllPeriods;
        Reload(Selected?.Item.Id);
        Editor?.ReloadChoices();
    });

    /// <summary>只列出某一期的憑證。</summary>
    public void ShowPeriod(string period)
    {
        Refresh();
        SelectedPeriod = Periods.FirstOrDefault(choice => choice.Code == period) ?? AllPeriods;
    }

    /// <summary>用準備好的內容新增憑證。</summary>
    /// <exception cref="UserErrorException">正在輸入或預覽另一張憑證。</exception>
    public void NewFrom(DocumentInput input) =>
        Editor = IsIdle ? new DocumentEditorViewModel(workspace, template: input) : throw new UserErrorException("憑證頁還有沒存檔的內容。請先到憑證頁存檔或取消，再新增憑證。");

    /// <summary>讀取檔案並顯示預覽。</summary>
    public void PreviewImport(string path) => Try(() => Import = new ImportViewModel(workspace.Documents.PreviewImport(path)));

    partial void OnSelectedPeriodChanged(Choice? value)
    {
        if (value is not null)
        {
            Try(() => Reload(Selected?.Item.Id));
        }
    }

    partial void OnSelectedChanged(DocumentRow? value) => Try(() =>
    {
        Detail = value is null ? null : workspace.Documents.Get(value.Item.Id);
        Attachments = Detail is { } detail ? AttachmentsViewModel.ForDocument(workspace, detail.Id, canChange: !detail.IsRemoved) : null;
        if (Attachments is { } attachments)
        {
            attachments.Items.CollectionChanged += (_, _) => value!.AttachmentCount = attachments.Items.Count;
        }
    });

    private void Reload(string? selectId)
    {
        Items.Clear();
        foreach (var item in workspace.Documents.List(SelectedPeriod?.Code ?? ""))
        {
            Items.Add(new DocumentRow(item));
        }

        Selected = Items.FirstOrDefault(row => row.Item.Id == selectId);
        OnPropertyChanged(nameof(UnclassifiedCount));
        OnPropertyChanged(nameof(DraftCount));
        OnPropertyChanged(nameof(SummaryText));
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void New() => Try(() => Editor = new DocumentEditorViewModel(workspace));

    [RelayCommand]
    private void Edit() => Try(() => Editor = new DocumentEditorViewModel(workspace, workspace.Documents.Get(Detail!.Id)));

    [RelayCommand]
    private void CancelEdit()
    {
        ClearMessages();
        (Editor, Import) = (null, null);
        Refresh();
    }

    [RelayCommand]
    private void Save()
    {
        var editor = Editor!;
        Try(() =>
        {
            var (id, warnings) = editor.Save();
            Editor = null;
            Show(id, warnings.Count == 0 ? "已儲存憑證。" : "已儲存憑證，請留意下方的提醒。");
        });
    }

    [RelayCommand]
    private void ConfirmImport()
    {
        var preview = Import!.Preview;
        Try(() =>
        {
            workspace.Documents.Import(preview);
            Import = null;
            Show(null, $"已匯入 {preview.NewCount} 筆。" + (preview.UnclassifiedCount > 0 ? $"其中 {preview.UnclassifiedCount} 筆待分類，請選擇科目後才會入帳。" : ""));
        });
    }

    [RelayCommand]
    private void Post() => Try(() =>
    {
        workspace.Documents.PostDrafts([Detail!.Id]);
        Show(Detail.Id, "已過帳。");
    });

    [RelayCommand]
    private void PostAll() => Ask($"要將這裡的 {DraftCount} 張草稿全部過帳嗎？過帳後不能直接修改，只能沖銷後更正。", "全部過帳", () =>
    {
        var count = workspace.Documents.PostDrafts([.. Items.Where(row => row.Item.StatusName == "草稿").Select(row => row.Item.Id)]);
        Show(null, $"已過帳 {count} 張。");
    });

    [RelayCommand]
    private void ClassifyAll() => Try(() =>
    {
        var count = workspace.Documents.ClassifyAll();
        Show(null, count > 0 ? $"已為 {count} 張憑證帶入過去的分類。" : "沒有可以帶入的分類。請先為每個對象分類一張，再按一次。");
    });

    [RelayCommand]
    private void Remove()
    {
        var id = Detail!.Id;
        Ask("要移除這張憑證的登錄嗎？它不會列入申報，也不能再修改；資料與附件仍會保留。", "移除登錄", () =>
        {
            workspace.Documents.Remove(id);
            Show(id, "已移除登錄。");
        });
    }

    [RelayCommand]
    private void Reopen()
    {
        var detail = Detail!;
        Ask($"要沖銷傳票 {detail.VoucherNumber}，讓這張憑證可以更正嗎？原傳票會保留。", "沖銷後更正", () =>
        {
            workspace.Documents.Reopen(detail.Id);
            Show(detail.Id, $"已沖銷 {detail.VoucherNumber}，修改後請再過帳。");
            Editor = new DocumentEditorViewModel(workspace, workspace.Documents.Get(detail.Id));
        });
    }

    /// <summary>重新讀取清單並選取指定的憑證；不在目前期別時改看全部。</summary>
    private void Show(string? id, string notice)
    {
        Refresh();
        if (id is not null)
        {
            Reload(id);
            if (Selected is null)
            {
                SelectedPeriod = AllPeriods;
                Reload(id);
            }
        }

        Notice = notice;
    }
}
