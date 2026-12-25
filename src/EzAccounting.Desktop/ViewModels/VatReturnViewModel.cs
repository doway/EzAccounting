using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>申報書的一列，金額前面標示官方的欄位代號。</summary>
public sealed record VatRowDisplay(VatRow Row)
{
    public string AmountText => Text(Row.AmountBox, Row.Amount);

    public string TaxText => Text(Row.TaxBox, Row.Tax);

    public bool CanOpen => Row.HasSources && (Row.Amount ?? 0, Row.Tax ?? 0) != (0, 0);

    private static string Text(int? box, decimal? value) => box is { } code ? $"[{code}] {InputText.Of(value ?? 0)}" : "";
}

public sealed record VatSectionDisplay(string Name, IReadOnlyList<VatRowDisplay> Rows);

/// <summary>某一欄的來源憑證。</summary>
public sealed record VatSourcesDisplay(string Title, IReadOnlyList<VatSource> Items, string TotalText, bool HasInclusive);

public sealed partial class VatReturnViewModel(Workspace workspace) : PageViewModel
{
    private bool _isLoading;

    public override string Title => "營業稅";

    public ObservableCollection<VatPeriodItem> Periods { get; } = [];

    [ObservableProperty]
    public partial VatPeriodItem? SelectedPeriod { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(ResultText), nameof(ProblemText), nameof(WarningText), nameof(HasRefund), nameof(Sections), nameof(IsReturnVisible))]
    public partial VatReturnDetail? Return { get; private set; }

    /// <summary>正在查看某一欄的來源時才有值。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReturnVisible))]
    public partial VatSourcesDisplay? Sources { get; private set; }

    /// <summary>上期留抵稅額。第一次申報的期別可以手動填。</summary>
    [ObservableProperty]
    public partial string CarriedForward { get; set; } = "";

    [ObservableProperty]
    public partial DateTime? FiledOn { get; set; }

    public bool IsReturnVisible => Return is not null && Sources is null;

    public string ResultText => Return switch
    {
        null => "",
        { Payable: > 0 } view => $"應繳 {InputText.Of(view.Payable)} 元",
        { Refund: > 0 } view => $"可退稅 {InputText.Of(view.Refund)} 元，留抵 {InputText.Of(view.CarryForward)} 元",
        { CarryForward: > 0 } view => $"不用繳稅，留抵 {InputText.Of(view.CarryForward)} 元到下一期",
        _ => "不用繳稅，但仍要申報",
    };

    public string? ProblemText => Return?.Problems is { Count: > 0 } problems ? string.Join('\n', problems) : null;

    public string? WarningText => Return?.Warnings is { Count: > 0 } warnings ? string.Join('\n', warnings) : null;

    public bool HasRefund => Return?.RefundItems.Count > 0;

    public IReadOnlyList<VatSectionDisplay> Sections =>
        [.. (Return?.Sections ?? []).Select(section => new VatSectionDisplay(section.Name, [.. section.Rows.Select(row => new VatRowDisplay(row))]))];

    public override void Refresh() => Try(() =>
    {
        var selected = SelectedPeriod?.Code ?? workspace.VatReturns.DefaultPeriod();

        // 期別的狀態沒變時也要重新讀取，例如剛在公司頁補完資料
        SelectedPeriod = null;
        Periods.Clear();
        foreach (var period in workspace.VatReturns.ListPeriods())
        {
            Periods.Add(period);
        }

        SelectedPeriod = Periods.FirstOrDefault(period => period.Code == selected) ?? Periods[0];
    });

    public void ShowPeriod(string period)
    {
        Refresh();
        SelectedPeriod = Periods.FirstOrDefault(item => item.Code == period) ?? SelectedPeriod;
    }

    /// <summary>產生申報檔到使用者選的資料夾。</summary>
    public void Generate(string folder) => Try(() =>
    {
        var period = Return!.Period;
        var output = workspace.VatReturns.Generate(period, InputText.Amount(CarriedForward, "上期留抵稅額"), folder);
        Refresh();
        Notice = $"已產生申報檔：{output}\n請把裡面的兩個檔案匯入 Windows 的官方申報軟體，審核並上傳後，再回來按「標示已申報」。";
    });

    public void Export(string folder) => Try(() => Notice = $"已輸出申報檔：{workspace.VatReturns.Export(Return!.Period, folder)}");

    partial void OnSelectedPeriodChanged(VatPeriodItem? value)
    {
        if (value is not null)
        {
            Sources = null;
            Try(() => Load(value.Code, carriedForward: null));
        }
    }

    partial void OnCarriedForwardChanged(string value)
    {
        // 打到一半的文字不處理，產生時才檢查
        if (!_isLoading && Return is { CanEditCarriedForward: true } view && (value.Trim().Length == 0 || InputText.TryAmount(value, out _)))
        {
            Try(() => Return = workspace.VatReturns.Get(view.Period, InputText.Amount(value, "上期留抵稅額")));
        }
    }

    private void Load(string period, decimal? carriedForward)
    {
        _isLoading = true;
        try
        {
            Return = workspace.VatReturns.Get(period, carriedForward);
            CarriedForward = InputText.Of(Return.CarriedForward);
            FiledOn = InputText.Date(workspace.VatReturns.Today);
        }
        finally
        {
            _isLoading = false;
        }
    }

    [RelayCommand]
    private void ShowSources(VatRowDisplay display) => Try(() =>
    {
        var row = display.Row;
        var items = workspace.VatReturns.Sources(Return!.Period, row);
        var totals = new[] { row.Amount is { } amount ? $"金額 {InputText.Of(amount)}" : "", row.Tax is { } tax ? $"稅額 {InputText.Of(tax)}" : "" };
        Sources = new VatSourcesDisplay(
            row.Name, items, $"申報書：{string.Join('、', totals.Where(text => text.Length > 0))}", items.Any(item => item.IsInclusive));
    });

    [RelayCommand]
    private void HideSources() => Sources = null;

    [RelayCommand]
    private void MarkFiled()
    {
        var view = Return!;
        if (InputText.Date(FiledOn) is not { } filedOn)
        {
            Error = "請選擇申報日期。";
            return;
        }

        Ask(
            $"確定已經在官方軟體上傳 {view.Name}的申報檔了嗎？標示後會鎖住這一期的憑證，並產生結轉傳票。", "已經上傳，標示已申報", () =>
            {
                workspace.VatReturns.MarkFiled(view.Period, filedOn);
                Refresh();
                Notice = $"{view.Name}已標示為申報完成。";
            });
    }

    [RelayCommand]
    private void CancelFiling()
    {
        var view = Return!;
        Ask(
            $"要取消 {view.Name}的申報紀錄嗎？憑證會解除鎖定，結轉傳票會沖銷，原紀錄仍保留。這只改變本程式的紀錄，不會撤回已經送出的申報。",
            "取消申報紀錄", () =>
            {
                workspace.VatReturns.Cancel(view.Period);
                Refresh();
                Notice = $"已取消 {view.Name}的申報紀錄。更正後請重新產生申報檔，並在官方軟體更正申報。";
            });
    }
}
