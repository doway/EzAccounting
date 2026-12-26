using CommunityToolkit.Mvvm.ComponentModel;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

public sealed partial class RevaluationItemViewModel(RevaluationItem item, Action changed) : ObservableObject
{
    public RevaluationItem Item { get; } = item;

    public bool CanExclude => Item.DocumentId.Length > 0;

    public string Amounts => $"{Item.AmountText}　帳面 {InputText.Of(Item.Book)} 元";

    /// <summary>已經用其他方式收款的憑證要取消勾選。</summary>
    [ObservableProperty]
    public partial bool IsIncluded { get; set; } = true;

    partial void OnIsIncludedChanged(bool value) => changed();
}

public sealed partial class RevaluationRateViewModel(string currency, Action changed) : ObservableObject
{
    public string Currency { get; } = currency;

    public string RateLabel => $"1 {Currency} 等於多少新臺幣";

    [ObservableProperty]
    public partial string Rate { get; set; } = "";

    [ObservableProperty]
    public partial string Source { get; set; } = "";

    partial void OnRateChanged(string value) => changed();

    partial void OnSourceChanged(string value) => changed();
}

/// <summary>外幣的年底評價。</summary>
public sealed partial class RevaluationViewModel : ObservableObject
{
    private readonly RevaluationService _service;

    public RevaluationViewModel(RevaluationService service)
    {
        _service = service;
        Years = service.Years();
        SelectedYear = Years[0];
        Load();
    }

    public IReadOnlyList<int> Years { get; }

    [ObservableProperty]
    public partial int SelectedYear { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<RevaluationItemViewModel> Items { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<RevaluationRateViewModel> Rates { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<LineDisplay> Preview { get; private set; } = [];

    /// <summary>未實現兌換損益，或還缺少什麼。</summary>
    [ObservableProperty]
    public partial string PreviewText { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsRepeated { get; private set; }

    /// <summary>這一年還不能評價的原因；要先解決，不必填匯率。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady))]
    public partial string? Problem { get; private set; }

    public bool IsReady => Problem is null;

    [ObservableProperty]
    public partial bool CanPost { get; private set; }

    public RevaluationInput ToInput() => new(
        SelectedYear, [.. Rates.Select(rate => new RevaluationRate(rate.Currency, InputText.Amount(rate.Rate, $"{rate.Currency} 的匯率"), rate.Source))],
        [.. Items.Where(item => !item.IsIncluded).Select(item => item.Item.DocumentId)]);

    partial void OnSelectedYearChanged(int value) => Load();

    private void Load()
    {
        RevaluationDetail detail;
        try
        {
            detail = _service.Get(SelectedYear);
        }
        catch (UserErrorException exception)
        {
            (Items, Rates, Preview, PreviewText, CanPost, Problem) = ([], [], [], "", false, exception.Message);
            return;
        }

        Problem = detail.Problem;
        Items = [.. detail.Items.Select(item => new RevaluationItemViewModel(item, Recalculate))];
        Rates = [.. detail.Currencies.Select(currency => new RevaluationRateViewModel(currency, Recalculate))];
        IsRepeated = detail.IsRepeated;
        Recalculate();
    }

    private void Recalculate()
    {
        if (Problem is not null)
        {
            (Preview, PreviewText, CanPost) = ([], "", false);
            return;
        }

        try
        {
            var preview = _service.Preview(ToInput());
            (Preview, PreviewText, CanPost) = ([.. preview.Lines.Select(LineDisplay.Of)], preview.Result, preview.Lines.Count > 0);
        }
        catch (UserErrorException exception)
        {
            (Preview, PreviewText, CanPost) = ([], exception.Message, false);
        }
    }
}
