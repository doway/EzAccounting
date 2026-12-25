using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

public sealed record ReportKindOption(ReportKind Kind, string Name);

public sealed record ComparisonOption(ReportComparison Comparison, string Name);

/// <param name="Id">null 代表全部科目。</param>
public sealed record AccountOption(string? Id, string Name);

/// <summary>報表：選擇種類與期間，點到明細，並匯出。</summary>
/// <param name="openVoucher">開啟一張傳票。</param>
public sealed partial class ReportsViewModel(Workspace workspace, Action<string> openVoucher) : PageViewModel
{
    private static readonly AccountOption AllAccounts = new(null, "全部科目");

    /// <summary>點到明細之前的報表，用來返回。</summary>
    private readonly Stack<ReportRequest> _history = [];

    private ReportRequest? _request;

    /// <summary>由程式更新選項時，不可再次觸發查詢。</summary>
    private bool _isUpdating;

    public override string Title => "報表";

    public static IReadOnlyList<ReportKindOption> Kinds { get; } = [.. ReportService.Titles.Select(item => new ReportKindOption(item.Key, item.Value))];

    public static IReadOnlyList<ComparisonOption> Comparisons { get; } =
        [new(ReportComparison.LastYear, "和去年同期比較"), new(ReportComparison.PreviousPeriod, "和前一段期間比較")];

    public ObservableCollection<ReportPreset> Presets { get; } = [];

    public ObservableCollection<string> Months { get; } = [];

    public ObservableCollection<AccountOption> Accounts { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasComparison), nameof(HasAccount))]
    public partial ReportKindOption? SelectedKind { get; set; }

    /// <summary>null 代表自訂的期間。</summary>
    [ObservableProperty]
    public partial ReportPreset? SelectedPreset { get; set; }

    [ObservableProperty]
    public partial string? From { get; set; }

    [ObservableProperty]
    public partial string? To { get; set; }

    [ObservableProperty]
    public partial ComparisonOption? SelectedComparison { get; set; }

    [ObservableProperty]
    public partial AccountOption? SelectedAccount { get; set; }

    /// <summary>期間不正確時為 null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport), nameof(Description), nameof(NoteText))]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial Report? Report { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TableMinWidth))]
    public partial ReportTable? Table { get; private set; }

    public double TableMinWidth => Table?.MinWidth ?? 0;

    /// <summary>目前所在的列；從傳票返回時捲動到這裡。</summary>
    [ObservableProperty]
    public partial ReportLine? SelectedLine { get; set; }

    public bool HasReport => Report is not null;

    public bool HasComparison => SelectedKind?.Kind is ReportKind.IncomeStatement or ReportKind.BalanceSheet;

    public bool HasAccount => SelectedKind?.Kind is ReportKind.GeneralLedger;

    public string Description => Report is { } report ? $"{report.PeriodText}　{Report.UnitText}　點選一列可以看明細" : "";

    public string NoteText => string.Join('\n', Report?.Notes ?? []);

    public override void Refresh() => Try(() =>
    {
        Update(() =>
        {
            Replace(Presets, workspace.Reports.Presets());
            Replace(Months, workspace.Reports.Months());
            Replace(Accounts, [AllAccounts, .. workspace.Accounts.List().Select(account => new AccountOption(account.Id, account.Display))]);
        });
        var line = SelectedLine is { } selected ? Table?.Lines.IndexOf(selected) : null;
        Load(_request ?? new ReportRequest(ReportKind.IncomeStatement, Presets[0].From, Presets[0].To, Presets[0].Comparison));
        SelectedLine = line is { } index && index < Table?.Lines.Count ? Table.Lines[index] : null;
    });

    /// <summary>指定要顯示的報表；切換到這一頁時才讀取。</summary>
    public void ShowReport(ReportRequest request)
    {
        _history.Clear();
        (_request, SelectedLine) = (request, null);
    }

    /// <summary>點選一列：科目開啟總分類帳，分錄開啟傳票。</summary>
    public void Open(ReportLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        SelectedLine = line;
        Try(() =>
        {
            switch (line.Row.Link)
            {
                case { Report: { } request }:
                    _history.Push(_request!);
                    Load(request);
                    break;
                case { VoucherId: { } id }:
                    openVoucher(id);
                    break;
            }
        });
    }

    public void Export(string path, bool isPdf) => Try(
        () => ReportFile.Save(path, isPdf ? ReportPdf.Write(Report!) : ReportFile.Csv(Report!)), $"已匯出：{path}");

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back() => Try(() => Load(_history.Pop()));

    private bool CanGoBack() => _history.Count > 0;

    partial void OnSelectedKindChanged(ReportKindOption? value) => Change(request =>
    {
        // 自己選擇另一種報表時，不再返回之前的明細
        _history.Clear();
        return request with { Kind = value!.Kind, AccountId = null };
    });

    partial void OnSelectedPresetChanged(ReportPreset? value)
    {
        if (value is not null)
        {
            Change(request => request with { From = value.From, To = value.To, Comparison = value.Comparison });
        }
    }

    partial void OnFromChanged(string? value) => Change(request => request with { From = value! });

    partial void OnToChanged(string? value) => Change(request => request with { To = value! });

    partial void OnSelectedComparisonChanged(ComparisonOption? value) => Change(request => request with { Comparison = value!.Comparison });

    partial void OnSelectedAccountChanged(AccountOption? value) => Change(request => request with { AccountId = value!.Id });

    private void Change(Func<ReportRequest, ReportRequest> change)
    {
        if (!_isUpdating)
        {
            Try(() => Load(change(_request!)));
        }
    }

    /// <summary>讀取報表，並讓選項和報表一致。期間不正確時清除報表，避免看到舊的數字。</summary>
    private void Load(ReportRequest request)
    {
        _request = request;
        Update(() =>
        {
            SelectedKind = Kinds.Single(option => option.Kind == request.Kind);
            (From, To) = (request.From, request.To);
            SelectedPreset = Presets.FirstOrDefault(preset => preset.From == request.From && preset.To == request.To && preset == SelectedPreset)
                ?? Presets.FirstOrDefault(preset => preset.From == request.From && preset.To == request.To);
            SelectedComparison = Comparisons.Single(option => option.Comparison == request.Comparison);
            SelectedAccount = Accounts.FirstOrDefault(option => option.Id == request.AccountId);
        });
        (Report, Table, SelectedLine) = (null, null, null);
        var report = workspace.Reports.Create(request);
        (Table, Report) = (ReportTable.Create(report), report);
    }

    private void Update(Action action)
    {
        _isUpdating = true;
        try
        {
            action();
        }
        finally
        {
            _isUpdating = false;
        }
    }

    private static void Replace<T>(ObservableCollection<T> items, IEnumerable<T> values)
    {
        items.Clear();
        foreach (var value in values)
        {
            items.Add(value);
        }
    }
}
