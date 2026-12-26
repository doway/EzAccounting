using CommunityToolkit.Mvvm.ComponentModel;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>一筆待處理交易的入帳內容。依分類只顯示需要的欄位，並隨時預覽分錄。</summary>
public sealed partial class PayPalEntryViewModel : ObservableObject
{
    private readonly PayPalService _service;
    private readonly PayPalDetail _detail;
    private readonly bool _isLoaded;

    public PayPalEntryViewModel(PayPalService service, PayPalDetail detail)
    {
        (_service, _detail) = (service, detail);
        var suggestion = detail.Suggestion;
        Document = detail.Documents.FirstOrDefault(match => match.Id == suggestion.DocumentId);
        Pair = detail.Pairs.FirstOrDefault(match => match.Id == suggestion.PairId);
        Account = detail.Accounts.FirstOrDefault(account => account.Id == suggestion.AccountId);
        _isLoaded = true;
        Recalculate();
    }

    public string Id => _detail.Item.Id;

    public string? PairId => HasPair ? Pair?.Id : null;

    public IReadOnlyList<PayPalMatch> Documents => _detail.Documents;

    public IReadOnlyList<PayPalMatch> Pairs => _detail.Pairs;

    public IReadOnlyList<AccountItem> Accounts => _detail.Accounts;

    [ObservableProperty]
    public partial PayPalMatch? Document { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRate), nameof(RateLabel))]
    public partial PayPalMatch? Pair { get; set; }

    [ObservableProperty]
    public partial AccountItem? Account { get; set; }

    [ObservableProperty]
    public partial string Rate { get; set; } = "";

    [ObservableProperty]
    public partial string RateSource { get; set; } = "";

    [ObservableProperty]
    public partial string TwdAmount { get; set; } = "";

    /// <summary>會產生的分錄；還沒填完時是空的。</summary>
    [ObservableProperty]
    public partial IReadOnlyList<LineDisplay> Preview { get; private set; } = [];

    /// <summary>傳票的日期、說明與兌換損益，或還缺少什麼。</summary>
    [ObservableProperty]
    public partial string PreviewText { get; private set; } = "";

    public bool HasDocument => _detail.Documents.Count > 0;

    public bool HasPair => _detail.Pairs.Count > 0;

    public bool HasAccount => _detail.Accounts.Count > 0;

    public bool HasRate => _detail.NeedsRate && (_detail.Item.Kind != "Conversion" || Pair?.Currency != "TWD");

    public bool HasTwdAmount => _detail.Item is { Kind: "Withdrawal" } or { Kind: "Other", Currency: not "TWD" };

    public string RateLabel =>
        $"匯率（1 {(_detail.Item is { Kind: "Conversion", Gross: < 0 } ? Pair?.Currency ?? "換入的幣別" : _detail.Item.Currency)} 等於多少新臺幣）";

    public string AccountLabel => _detail.Item.Kind == "Withdrawal" ? "存入的科目" : _detail.Item.Gross > 0 ? "這筆錢的來源" : "用途";

    public string TwdAmountLabel => _detail.Item.Kind == "Withdrawal" ? "銀行實際入帳（新臺幣）" : "或不填匯率，直接填新臺幣金額";

    /// <summary>重新讀取後，放回還可以使用的內容。</summary>
    public void Restore(PayPalEntryViewModel previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        (Rate, RateSource, TwdAmount) = (previous.Rate, previous.RateSource, previous.TwdAmount);
        Document = Documents.FirstOrDefault(match => match.Id == previous.Document?.Id) ?? Document;
        Pair = Pairs.FirstOrDefault(match => match.Id == previous.Pair?.Id) ?? Pair;
        Account = Accounts.FirstOrDefault(account => account.Id == previous.Account?.Id) ?? Account;
    }

    /// <summary>數字看不懂時丟出 <see cref="UserErrorException"/>。</summary>
    public PayPalEntry ToEntry() => new()
    {
        DocumentId = Document?.Id ?? "",
        PairId = Pair?.Id ?? "",
        AccountId = Account?.Id ?? "",
        Rate = HasRate ? InputText.Amount(Rate, "匯率") : 0,
        RateSource = RateSource,
        TwdAmount = HasTwdAmount ? InputText.Amount(TwdAmount, "新臺幣金額") : 0,
    };

    partial void OnDocumentChanged(PayPalMatch? value) => Recalculate();

    partial void OnPairChanged(PayPalMatch? value) => Recalculate();

    partial void OnAccountChanged(AccountItem? value) => Recalculate();

    partial void OnRateChanged(string value) => Recalculate();

    partial void OnRateSourceChanged(string value) => Recalculate();

    partial void OnTwdAmountChanged(string value) => Recalculate();

    private void Recalculate()
    {
        if (!_isLoaded)
        {
            return;
        }

        try
        {
            var preview = _service.Preview(Id, ToEntry());
            Preview = [.. preview.Lines.Select(LineDisplay.Of)];
            PreviewText = $"{preview.Date:yyyy-MM-dd}　{preview.Description}" + (preview.Result.Length > 0 ? $"\n{preview.Result}" : "");
        }
        catch (UserErrorException exception)
        {
            (Preview, PreviewText) = ([], exception.Message);
        }
    }
}
