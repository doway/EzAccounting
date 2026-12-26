using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>不可改成 record：內容相同但重新讀取的列要視為不同，選取後才會重新載入。</summary>
public sealed class PayPalRow(PayPalItem item)
{
    public PayPalItem Item { get; } = item;

    public string Heading => Item.Counterpart.Length > 0 ? Item.Counterpart : Item.TypeName.Length > 0 ? Item.TypeName : Item.KindName;

    public string Status => $"{Item.KindName}　{Item.StatusName}";

    public string DateText => $"{Item.Date:yyyy-MM-dd}";

    /// <summary>不需要入帳的比較淡。</summary>
    public double Opacity => Item is { IsPosted: false, IsPending: false } ? 0.5 : 1;
}

/// <summary>一個幣別的核對，由上往下相加。</summary>
public sealed record PayPalBalanceRow(PayPalBalance Balance)
{
    public string Book => Balance.Text(Balance.Book);

    public string BookTwd => Balance.Currency == "TWD" ? "" : $"新臺幣帳面 {InputText.Of(Balance.BookTwd)} 元";

    public string Pending => Balance.Text(Balance.Pending);

    public string Held => Balance.Text(Balance.Held);

    public string PayPal => Balance.PayPal is { } amount ? Balance.Text(amount) : "檔案沒有餘額，無法核對";

    public string Result => Balance.Difference switch
    {
        null => "",
        0 => "和 PayPal 一致",
        { } difference => $"相差 {Balance.Text(difference)}。可能少匯入了某段期間的明細，或漏掉其他幣別。",
    };
}

/// <summary>PayPal：匯入明細、對應憑證、入帳與年底評價。</summary>
/// <param name="openVoucher">開啟一張傳票。</param>
/// <param name="openDocument">用準備好的內容新增憑證。</param>
public sealed partial class PayPalViewModel(Workspace workspace, Action<string> openVoucher, Action<DocumentInput> openDocument) : PageViewModel
{
    private bool _isLoading;

    public override string Title => "PayPal";

    public static IReadOnlyList<Choice> Filters { get; } = [new("pending", "待處理"), new("all", "全部交易")];

    public ObservableCollection<PayPalRow> Items { get; } = [];

    [ObservableProperty]
    public partial Choice SelectedFilter { get; set; } = Filters[0];

    [ObservableProperty]
    public partial PayPalRow? Selected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsDetailVisible), nameof(IsSummaryVisible), nameof(IsPosted), nameof(CanRemoveImport), nameof(NoteText), nameof(HasKinds), nameof(CanCreateDocument))]
    public partial PayPalDetail? Detail { get; private set; }

    /// <summary>選取的交易還沒入帳時才有值。</summary>
    [ObservableProperty]
    public partial PayPalEntryViewModel? Entry { get; private set; }

    [ObservableProperty]
    public partial Choice? SelectedKind { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<PayPalBalanceRow> Balances { get; private set; } = [];

    /// <summary>正在預覽匯入檔時才有值。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailVisible), nameof(IsSummaryVisible), nameof(IsIdle))]
    public partial PayPalImportViewModel? Import { get; private set; }

    /// <summary>正在做年底評價時才有值。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailVisible), nameof(IsSummaryVisible), nameof(IsIdle))]
    public partial RevaluationViewModel? Revaluation { get; private set; }

    [ObservableProperty]
    public partial bool CanRevalue { get; private set; }

    public bool IsIdle => Import is null && Revaluation is null;

    public bool IsDetailVisible => IsIdle && Detail is not null;

    public bool IsSummaryVisible => IsIdle && Detail is null;

    public bool IsPosted => Detail is { Item.IsPosted: true };

    public bool HasKinds => Detail is { Kinds.Count: > 0 };

    public bool CanRemoveImport => Detail is { CanRemoveImport: true };

    /// <summary>收款還沒有對應的憑證時，由這裡帶入新憑證。</summary>
    public bool CanCreateDocument => Detail is { Item: { IsPending: true, Kind: "Receipt" }, Documents.Count: 0 };

    public string? NoteText => Detail is { Notes.Count: > 0 } detail ? string.Join('\n', detail.Notes) : null;

    public string SummaryText => Balances.Count == 0
        ? "還沒有 PayPal 交易。請到 PayPal 的 Reports → Activity download 下載英文版的 CSV（包含所有幣別），再按「匯入」。程式不會連線 PayPal，也不需要帳號密碼。"
        : Items.Count == 0 ? "沒有待處理的交易。"
        : "從左邊選一筆交易。建議由舊到新處理，平均成本才會符合實際情況。";

    public override void Refresh() => Try(() =>
    {
        var typed = Entry;
        Reload(Selected?.Item.Id);
        if (typed is not null && Entry?.Id == typed.Id)
        {
            // 去新增憑證或科目再回來時，保留已輸入的內容
            Entry.Restore(typed);
        }
    });

    public void PreviewImport(string path) => Try(() => Import = new PayPalImportViewModel(workspace.PayPal, path));

    partial void OnSelectedFilterChanged(Choice value) => Try(() => Reload(Selected?.Item.Id));

    partial void OnSelectedChanged(PayPalRow? value) => Try(() => Load(value?.Item.Id));

    partial void OnSelectedKindChanged(Choice? value)
    {
        // 切換交易時選單會先保留上一筆的分類，不可寫到這一筆
        if (!_isLoading && value is not null && Detail is { } detail && value.Code != detail.Item.Kind)
        {
            Try(() =>
            {
                workspace.PayPal.SetKind(detail.Item.Id, value.Code);
                Show(detail.Item.Id, null);
            });
        }
    }

    private void Load(string? id)
    {
        var detail = id is null ? null : workspace.PayPal.Get(id);
        _isLoading = true;
        try
        {
            Detail = detail;
            SelectedKind = detail?.Kinds.FirstOrDefault(kind => kind.Code == detail.Item.Kind);
        }
        finally
        {
            _isLoading = false;
        }

        // 收款還沒有對應的憑證時，要先新增憑證
        Entry = detail is { Item: { IsPending: true, Kind: not "Unknown" } } && !CanCreateDocument ? new PayPalEntryViewModel(workspace.PayPal, detail) : null;
    }

    private void Reload(string? selectId)
    {
        Items.Clear();
        foreach (var item in workspace.PayPal.List(pendingOnly: SelectedFilter.Code == "pending"))
        {
            Items.Add(new PayPalRow(item));
        }

        Balances = [.. workspace.PayPal.Balances().Select(balance => new PayPalBalanceRow(balance))];
        CanRevalue = workspace.Revaluation.Years().Count > 0;
        Selected = Items.FirstOrDefault(row => row.Item.Id == selectId);
        OnPropertyChanged(nameof(SummaryText));
    }

    [RelayCommand]
    private void Post() => Try(() =>
    {
        var entry = Entry!;
        var number = workspace.PayPal.Post(entry.Id, entry.ToEntry());

        // 接著處理下一筆較新的交易
        var index = Items.IndexOf(Selected!);
        var next = Items.Take(index).LastOrDefault(row => row.Item.IsPending && row.Item.Id != entry.PairId)?.Item.Id;
        Show(SelectedFilter.Code == "pending" ? next : entry.Id, $"已過帳，傳票 {number}。");
    });

    [RelayCommand]
    private void Undo()
    {
        var item = Detail!.Item;
        Ask($"要取消這筆交易的入帳嗎？會以沖銷傳票沖銷 {item.VoucherNumber}，原傳票會保留。", "取消入帳", () =>
        {
            workspace.PayPal.Undo(item.Id);
            Show(item.Id, $"已沖銷 {item.VoucherNumber}，可以重新入帳。");
        });
    }

    [RelayCommand]
    private void OpenVoucher() => Try(() => openVoucher(Detail!.VoucherId!));

    [RelayCommand]
    private void CreateDocument() => Try(() => openDocument(workspace.PayPal.PrefillDocument(Detail!.Item.Id)));

    [RelayCommand]
    private void RemoveImport()
    {
        var id = Detail!.Item.Id;
        Ask("要復原包含這筆交易的整次匯入嗎？那次匯入的交易會全部移除，之後可以重新匯入。", "復原匯入", () =>
        {
            workspace.PayPal.RemoveImport(id);
            Show(null, "已復原那次匯入。");
        });
    }

    [RelayCommand]
    private void ConfirmImport() => Try(() =>
    {
        var preview = Import!.Preview;
        workspace.PayPal.Import(preview);
        Import = null;
        SelectedFilter = Filters[0];
        Show(null, $"已匯入 {preview.NewCount} 筆。請核對下方的餘額，再由舊到新處理。");
    });

    [RelayCommand]
    private void StartRevaluation() => Try(() => Revaluation = new RevaluationViewModel(workspace.Revaluation));

    [RelayCommand]
    private void ConfirmRevaluation() => Try(() =>
    {
        var revaluation = Revaluation!;
        var number = workspace.Revaluation.Post(revaluation.ToInput());
        Revaluation = null;
        Show(null, number is null ? "沒有差額，不需要評價。" : $"已記錄 {revaluation.SelectedYear} 年底評價，傳票 {number}，並在次年 1 月 1 日迴轉。");
    });

    [RelayCommand]
    private void Cancel()
    {
        ClearMessages();
        (Import, Revaluation) = (null, null);
        Refresh();
    }

    private void Show(string? id, string? notice)
    {
        Reload(id);
        Notice = notice;
    }
}
