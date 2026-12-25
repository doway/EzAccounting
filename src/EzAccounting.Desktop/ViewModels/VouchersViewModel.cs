using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <param name="Month">null 代表全部月份。</param>
public sealed record MonthOption(string? Month, string Name);

public sealed record VoucherRow(VoucherListItem Item)
{
    public string Date => Item.Date.ToString("yyyy-MM-dd");

    public string Heading => Item.IsPosted ? $"{Item.Number}　{Item.KindName}" : $"草稿　{Item.KindName}";

    public string Amount => InputText.Of(Item.Amount);

    public string Status => Item.StatusName;
}

public sealed partial class VouchersViewModel(Workspace workspace) : PageViewModel
{
    private static readonly MonthOption AllMonths = new(null, "全部月份");

    public override string Title => "傳票";

    public ObservableCollection<MonthOption> Months { get; } = [];

    public ObservableCollection<VoucherRow> Items { get; } = [];

    [ObservableProperty]
    public partial MonthOption? SelectedMonth { get; set; }

    [ObservableProperty]
    public partial VoucherRow? Selected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailLines), nameof(DetailLinks), nameof(CanEdit), nameof(CanPost), nameof(IsFromDocument), nameof(IsDetailVisible))]
    public partial VoucherDetail? Detail { get; private set; }

    /// <summary>正在新增或修改時才有值。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailVisible), nameof(IsHintVisible))]
    [NotifyCanExecuteChangedFor(nameof(NewCommand))]
    public partial VoucherEditorViewModel? Editor { get; private set; }

    [ObservableProperty]
    public partial DateTime? ReverseDate { get; set; }

    /// <summary>編輯中不能再開新的一張，避免遺失已輸入的內容。</summary>
    private bool CanStartNew => Editor is null;

    public bool IsDetailVisible => Editor is null && Detail is not null;

    public bool IsHintVisible => Editor is null && Detail is null;

    public bool CanPost => Detail is { IsPosted: false };

    /// <summary>由憑證產生的傳票只能到憑證頁修改。</summary>
    public bool CanEdit => CanPost && !IsFromDocument;

    public bool IsFromDocument => Detail?.DocumentId is not null;

    /// <summary>來源憑證的附件；不是由憑證產生時為 null。</summary>
    [ObservableProperty]
    public partial AttachmentsViewModel? Attachments { get; private set; }

    public IReadOnlyList<LineDisplay> DetailLines =>
        [.. (Detail?.Lines ?? []).Select(line => new LineDisplay(line.AccountName, InputText.OrBlank(line.Debit), InputText.OrBlank(line.Credit), line.Memo))];

    public string? DetailLinks => Detail switch
    {
        { ReversesNumber: { } number } => $"這張傳票沖銷了 {number}",
        { ReversedByNumber: { } number } => $"已被 {number} 沖銷",
        _ => null,
    };

    public override void Refresh() => Try(() =>
    {
        var month = SelectedMonth;
        Months.Clear();
        Months.Add(AllMonths);
        foreach (var period in workspace.Periods.List())
        {
            Months.Add(new MonthOption(period.Month, period.IsClosed ? $"{period.Month}（已關帳）" : period.Month));
        }

        SelectedMonth = Months.FirstOrDefault(option => option.Month == month?.Month) ?? AllMonths;
        Reload(Selected?.Item.Id);
        Editor?.ReloadChoices();
    });

    partial void OnSelectedMonthChanged(MonthOption? value)
    {
        if (value is not null)
        {
            Try(() => Reload(Selected?.Item.Id));
        }
    }

    partial void OnSelectedChanged(VoucherRow? value)
    {
        if (value is null)
        {
            Detail = null;
            return;
        }

        Try(() =>
        {
            Detail = workspace.Vouchers.Get(value.Item.Id);
            ReverseDate = InputText.Date(workspace.Vouchers.Today);
        });
    }

    partial void OnDetailChanged(VoucherDetail? value)
    {
        OnPropertyChanged(nameof(IsHintVisible));
        Attachments = value?.DocumentId is { } documentId ? AttachmentsViewModel.ForDocument(workspace, documentId, canChange: false) : null;
    }

    private void Reload(string? selectId)
    {
        Items.Clear();
        foreach (var item in workspace.Vouchers.List(SelectedMonth?.Month))
        {
            Items.Add(new VoucherRow(item));
        }

        Selected = Items.FirstOrDefault(row => row.Item.Id == selectId);
    }

    /// <summary>從其他頁面開啟一張傳票。</summary>
    public void ShowVoucher(string id)
    {
        if (Editor is not null)
        {
            throw new UserErrorException("傳票頁還有沒存檔的內容。請先到傳票頁存檔或取消，再開啟這張傳票。");
        }

        Show(id, null);
    }

    [RelayCommand(CanExecute = nameof(CanStartNew))]
    private void New() => Try(() => Editor = new VoucherEditorViewModel(workspace));

    [RelayCommand]
    private void Edit() => Try(() => Editor = new VoucherEditorViewModel(workspace, Detail));

    [RelayCommand]
    private void CancelEdit()
    {
        ClearMessages();
        Editor = null;
        Refresh();
    }

    [RelayCommand]
    private void SaveDraft() => Finish(_ => "已存成草稿，確認後再過帳。");

    [RelayCommand]
    private void SaveAndPost() => Finish(id => $"已過帳，號碼 {workspace.Vouchers.Post(id)}。");

    [RelayCommand]
    private void Post()
    {
        var id = Detail!.Id;
        Try(() =>
        {
            var number = workspace.Vouchers.Post(id);
            Show(id, $"已過帳，號碼 {number}。");
        });
    }

    [RelayCommand]
    private void Delete()
    {
        var id = Detail!.Id;
        Ask("要刪除這張草稿嗎？", "刪除", () =>
        {
            workspace.Vouchers.DeleteDraft(id);
            Show(null, "已刪除草稿。");
        });
    }

    [RelayCommand]
    private void Reverse()
    {
        var detail = Detail!;
        if (InputText.Date(ReverseDate) is not { } date)
        {
            Error = "請選擇沖銷日期。";
            return;
        }

        Ask($"要在 {date:yyyy-MM-dd} 沖銷 {detail.Number} 嗎？系統會新增一張借貸相反的傳票，原傳票會保留。", "沖銷", () =>
        {
            var reversal = workspace.Vouchers.Reverse(detail.Id, date);
            Show(reversal, $"已沖銷 {detail.Number}。");
        });
    }

    private void Finish(Func<string, string> complete)
    {
        var editor = Editor!;
        Try(() =>
        {
            var id = editor.Save();
            var notice = complete(id);
            Editor = null;
            Show(id, notice);
        });
    }

    /// <summary>重新讀取清單並選取指定的傳票；不在目前月份時改看全部。</summary>
    private void Show(string? id, string? notice)
    {
        Reload(id);
        if (id is not null && Selected is null)
        {
            SelectedMonth = AllMonths;
            Reload(id);
        }

        Notice = notice;
    }
}
