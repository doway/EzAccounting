using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

public sealed record EntryModeOption(EntryMode Mode, string Name);

/// <summary>預覽用的一筆分錄。</summary>
public sealed record LineDisplay(string AccountName, string Debit, string Credit, string Memo)
{
    public static LineDisplay Of(VoucherLineView line) => new(line.AccountName, InputText.OrBlank(line.Debit), InputText.OrBlank(line.Credit), line.Memo);
}

/// <summary>自行輸入分錄時的一列。</summary>
public sealed partial class LineEditor : ObservableObject
{
    /// <summary>可以選的科目。放在這裡，讓下拉選單的選項與選取值來自同一個物件。</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AccountItem> Choices { get; private set; } = [];

    [ObservableProperty]
    public partial AccountItem? Account { get; set; }

    [ObservableProperty]
    public partial string Debit { get; set; } = "";

    [ObservableProperty]
    public partial string Credit { get; set; } = "";

    [ObservableProperty]
    public partial string Memo { get; set; } = "";

    /// <summary>更換選項並保留原本選取的科目。</summary>
    public void SetChoices(IReadOnlyList<AccountItem> choices)
    {
        var selectedId = Account?.Id;
        Choices = choices;
        Account = choices.FirstOrDefault(item => item.Id == selectedId);
    }
}

/// <summary>新增或修改草稿。收入、支出、轉帳只填金額與科目，其他方式自行輸入分錄。</summary>
public sealed partial class VoucherEditorViewModel : ObservableObject
{
    private readonly Workspace _workspace;

    public VoucherEditorViewModel(Workspace workspace, VoucherDetail? draft = null)
    {
        _workspace = workspace;
        DraftId = draft?.Id;
        Date = InputText.Date(draft?.Date ?? workspace.Vouchers.Today);
        Description = draft?.Description ?? "";
        SelectedMode = Modes.First(option => option.Mode == (draft?.Mode ?? EntryMode.Expense));
        if (draft is null)
        {
            return;
        }

        if (IsSimple && draft.Lines is [{ Debit: > 0 } to, { Credit: > 0 } from]
            && ToChoices.Any(item => item.Id == to.AccountId) && FromChoices.Any(item => item.Id == from.AccountId))
        {
            Amount = InputText.Of(to.Debit);
            To = ToChoices.First(item => item.Id == to.AccountId);
            From = FromChoices.First(item => item.Id == from.AccountId);
            return;
        }

        // 無法用簡易方式表示的內容，改成逐筆顯示，避免遺失
        if (IsSimple)
        {
            SelectedMode = Modes.First(option => option.Mode == EntryMode.General);
        }

        Lines.Clear();
        foreach (var line in draft.Lines)
        {
            Append(new LineEditor
            {
                Account = ToChoices.FirstOrDefault(item => item.Id == line.AccountId),
                Debit = InputText.OrBlank(line.Debit),
                Credit = InputText.OrBlank(line.Credit),
                Memo = line.Memo,
            });
        }
    }

    public static IReadOnlyList<EntryModeOption> Modes { get; } =
    [
        new(EntryMode.Income, "收入"),
        new(EntryMode.Expense, "支出"),
        new(EntryMode.Transfer, "轉帳"),
        new(EntryMode.General, "自行輸入分錄"),
        new(EntryMode.Opening, "期初餘額"),
    ];

    /// <summary>已存成草稿時的識別碼。</summary>
    public string? DraftId { get; private set; }

    public string Title => DraftId is null ? "新增傳票" : "修改草稿";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSimple), nameof(IsManual), nameof(FromLabel), nameof(ToLabel))]
    public partial EntryModeOption SelectedMode { get; set; }

    [ObservableProperty]
    public partial DateTime? Date { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    public partial string Amount { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    public partial AccountItem? From { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    public partial AccountItem? To { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AccountItem> FromChoices { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<AccountItem> ToChoices { get; private set; } = [];

    public ObservableCollection<LineEditor> Lines { get; } = [];

    public bool IsSimple => SelectedMode.Mode is EntryMode.Income or EntryMode.Expense or EntryMode.Transfer;

    public bool IsManual => !IsSimple;

    public string FromLabel => SelectedMode.Mode switch
    {
        EntryMode.Income => "收入項目",
        EntryMode.Expense => "付款方式（自己先付的選「業主（股東）往來」）",
        _ => "從哪裡轉出",
    };

    public string ToLabel => SelectedMode.Mode switch
    {
        EntryMode.Income => "收到哪裡",
        EntryMode.Expense => "用途",
        _ => "轉到哪裡",
    };

    /// <summary>簡易輸入產生的分錄；資料還沒填完時為空。</summary>
    public IReadOnlyList<LineDisplay> Preview
    {
        get
        {
            if (!IsSimple || From is null || To is null || !InputText.TryAmount(Amount, out var amount) || amount <= 0)
            {
                return [];
            }

            return
            [
                .. VoucherService.BuildSimple(SelectedMode.Mode, amount, From.Id, To.Id).Select(line => new LineDisplay(
                    (line.AccountId == To.Id ? To : From).Display, InputText.OrBlank(line.Debit), InputText.OrBlank(line.Credit), "")),
            ];
        }
    }

    public string Totals
    {
        get
        {
            var (debit, credit) = (Sum(line => line.Debit), Sum(line => line.Credit));
            if (debit == 0 && credit == 0)
            {
                return "借方與貸方的合計必須相等";
            }

            var difference = Math.Abs(debit - credit);
            return $"借方 {InputText.Of(debit)}　貸方 {InputText.Of(credit)}　{(difference == 0 ? "已平衡" : $"相差 {InputText.Of(difference)}")}";
        }
    }

    /// <summary>儲存草稿。欄位有問題時丟出 <see cref="UserErrorException"/>，已輸入的內容不變。</summary>
    public string Save()
    {
        if (InputText.Date(Date) is not { } date)
        {
            throw new UserErrorException("請選擇日期。");
        }

        DraftId = _workspace.Vouchers.SaveDraft(DraftId, new VoucherInput(SelectedMode.Mode, date, Description, IsSimple ? SimpleLines() : ManualLines()));
        OnPropertyChanged(nameof(Title));
        return DraftId;
    }

    /// <summary>重新讀取可以選的科目，保留已經輸入的內容。</summary>
    public void ReloadChoices()
    {
        var (fromId, toId) = (From?.Id, To?.Id);
        var choices = _workspace.Vouchers.Choices(SelectedMode.Mode);
        (FromChoices, ToChoices) = (choices.From, choices.To);
        From = FromChoices.FirstOrDefault(item => item.Id == fromId);
        To = ToChoices.FirstOrDefault(item => item.Id == toId);
        foreach (var line in Lines)
        {
            line.SetChoices(ToChoices);
        }
    }

    partial void OnSelectedModeChanged(EntryModeOption value)
    {
        ReloadChoices();
        if (IsManual && Lines.Count == 0)
        {
            Append(new LineEditor());
            Append(new LineEditor());
        }

        if (value.Mode == EntryMode.Opening && Description.Length == 0)
        {
            Description = "期初餘額";
        }
    }

    private IReadOnlyList<LineInput> SimpleLines()
    {
        var amount = InputText.Amount(Amount, "金額");
        return amount <= 0 ? throw new UserErrorException("請填寫大於 0 的金額。")
            : From is null ? throw new UserErrorException($"請選擇{Short(FromLabel)}。")
            : To is null ? throw new UserErrorException($"請選擇{Short(ToLabel)}。")
            : VoucherService.BuildSimple(SelectedMode.Mode, amount, From.Id, To.Id);

        static string Short(string label) => label.Split('（')[0];
    }

    private List<LineInput> ManualLines() =>
    [
        .. Lines.Where(line => line.Account is not null || line.Debit.Length > 0 || line.Credit.Length > 0)
            .Select((line, index) => new LineInput(
                (line.Account ?? throw new UserErrorException($"請選擇第 {index + 1} 筆分錄的科目。")).Id,
                InputText.Amount(line.Debit, $"第 {index + 1} 筆的借方金額"),
                InputText.Amount(line.Credit, $"第 {index + 1} 筆的貸方金額"),
                line.Memo)),
    ];

    [RelayCommand]
    private void AddLine() => Append(new LineEditor());

    [RelayCommand]
    private void RemoveLine(LineEditor line)
    {
        line.PropertyChanged -= OnLineChanged;
        Lines.Remove(line);
        OnPropertyChanged(nameof(Totals));
    }

    private void Append(LineEditor line)
    {
        line.SetChoices(ToChoices);
        line.PropertyChanged += OnLineChanged;
        Lines.Add(line);
        OnPropertyChanged(nameof(Totals));
    }

    private void OnLineChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(Totals));

    private decimal Sum(Func<LineEditor, string> side) =>
        Lines.Sum(line => InputText.TryAmount(side(line), out var amount) ? amount : 0);
}
