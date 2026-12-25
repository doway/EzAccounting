using CommunityToolkit.Mvvm.ComponentModel;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>輸入或修改憑證。依種類只顯示需要的欄位，並自動帶入稅額與過去的分類。</summary>
public sealed partial class DocumentEditorViewModel : ObservableObject
{
    private readonly Workspace _workspace;
    private readonly string _month;
    private readonly DocumentInput _original;
    private bool _isTaxManual;
    private bool _isLoading = true;

    /// <param name="document">要修改的憑證；null 代表新增。</param>
    public DocumentEditorViewModel(Workspace workspace, DocumentDetail? document = null)
    {
        _workspace = workspace;
        Id = document?.Id;
        IsFiled = document?.IsFiled == true;
        IsLocked = IsFiled || document?.IsPosted == true;
        var input = document?.Input ?? new DocumentInput { Type = Types[0].Code, IssuedOn = workspace.Documents.Today };
        _month = document?.Input.IssuedOn is null ? input.Month : "";
        _original = input;

        SelectedType = Types.Single(type => type.Code == input.Type);
        Date = InputText.Date(input.IssuedOn);
        Number = input.Number;
        NumberEnd = input.NumberEnd;
        CounterpartTaxId = input.CounterpartTaxId;
        CounterpartName = input.CounterpartName;
        Amount = InputText.OrBlank(input.Amount);
        Treatment = TreatmentChoices.Single(choice => choice.Code == input.Treatment);
        Customs = CustomsChoices.FirstOrDefault(choice => choice.Code == input.Customs);
        NonDeductible = NonDeductibleChoices.Single(choice => choice.Code == input.NonDeductible);
        IsFixedAsset = input.IsFixedAsset;
        Description = input.Description;
        LoadChoices(input.AccountId, input.SettlementAccountId);
        ReloadPeriods();
        FilingPeriod = PeriodChoices.FirstOrDefault(choice => choice.Code == input.FilingPeriod) ?? FilingPeriod;
        Tax = InputText.Of(input.Tax);
        _isLoading = false;

        // 既有稅額和計算結果不同，代表憑證上就是如此，不可自動覆蓋
        _isTaxManual = document is not null && input.Tax != _workspace.Documents.SuggestTax(input);
        Recalculate();
    }

    public static IReadOnlyList<DocumentTypeItem> Types => DocumentService.Types;

    public static IReadOnlyList<Choice> CustomsChoices => DocumentService.CustomsChoices;

    public static IReadOnlyList<Choice> NonDeductibleChoices => DocumentService.NonDeductibleReasons;

    public string? Id { get; }

    public string Title => Id is null ? "新增憑證" : "修改憑證";

    /// <summary>已過帳：只能改申報期別、名稱與說明。</summary>
    public bool IsLocked { get; }

    /// <summary>所屬期別已申報：連申報期別也不能改。</summary>
    public bool IsFiled { get; }

    public string LockText => IsFiled
        ? "這一期的營業稅已經申報，這裡只能改名稱與說明。"
        : "傳票已過帳，這裡只能改名稱、申報期別與說明。要改金額或分類，請取消後按「沖銷後更正」。";

    public bool CanEditAll => !IsLocked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CounterpartLabel), nameof(NumberLabel), nameof(PurposeLabel), nameof(SettlementLabel))]
    public partial DocumentTypeItem SelectedType { get; set; }

    [ObservableProperty]
    public partial DateTime? Date { get; set; }

    [ObservableProperty]
    public partial string Number { get; set; }

    [ObservableProperty]
    public partial string NumberEnd { get; set; }

    [ObservableProperty]
    public partial string CounterpartTaxId { get; set; }

    [ObservableProperty]
    public partial string CounterpartName { get; set; }

    [ObservableProperty]
    public partial string Amount { get; set; }

    [ObservableProperty]
    public partial string Tax { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<Choice> TreatmentChoices { get; private set; } = [];

    [ObservableProperty]
    public partial Choice? Treatment { get; set; }

    [ObservableProperty]
    public partial Choice? Customs { get; set; }

    [ObservableProperty]
    public partial Choice? NonDeductible { get; set; }

    [ObservableProperty]
    public partial bool IsFixedAsset { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPeriodChoice))]
    public partial IReadOnlyList<Choice> PeriodChoices { get; private set; } = [];

    [ObservableProperty]
    public partial Choice? FilingPeriod { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AccountItem> PurposeChoices { get; private set; } = [];

    [ObservableProperty]
    public partial AccountItem? Purpose { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AccountItem> SettlementChoices { get; private set; } = [];

    [ObservableProperty]
    public partial AccountItem? Settlement { get; set; }

    /// <summary>會產生的分錄。</summary>
    [ObservableProperty]
    public partial IReadOnlyList<LineDisplay> Preview { get; private set; } = [];

    // 以下依種類與內容決定顯示哪些欄位

    public bool HasAmount => Treatment?.Code is not ("Void" or "Unused");

    public bool HasTreatment => SelectedType.HasTax;

    public bool HasTaxBox => SelectedType.HasTax && Treatment?.Code == "Taxable" && !IsTaxInclusive;

    public bool HasCustoms => !SelectedType.IsPurchase && !SelectedType.IsAllowance && Treatment?.Code == "ZeroRated";

    public bool HasDeduction => SelectedType is { IsPurchase: true, HasTax: true };

    public bool HasRange => SelectedType.CanBeVoid && (!HasAmount || CounterpartTaxId.Trim().Length == 0);

    public bool HasTaxId => HasAmount && SelectedType.Code != "32";

    public bool HasPeriodChoice => PeriodChoices.Count > 1;

    public string CounterpartLabel => SelectedType.IsPurchase ? "賣方名稱（可不填）" : "買方名稱（可不填）";

    public string TaxIdLabel => SelectedType switch
    {
        { IsPurchase: false } => "買方統一編號（個人留空）",
        { HasTax: false } or { Code: "22" } => "賣方統一編號（沒有可留空）",
        _ => "賣方統一編號",
    };

    public string NumberLabel => !SelectedType.HasTax ? "號碼（可不填）" : SelectedType.IsAllowance ? "原發票號碼" : "號碼";

    public string AmountLabel => !SelectedType.HasTax ? "金額（新臺幣）" : IsTaxInclusive ? "總額（含稅）" : "銷售額（未稅）";

    public string DateLabel => _month.Length > 0 ? $"日期（檔案只有 {_month}，可留空）" : "日期";

    public string PurposeLabel => SelectedType.IsPurchase ? "用途" : "收入項目";

    public string SettlementLabel => SelectedType.IsPurchase != SelectedType.IsAllowance ? "付款方式（自己先付的選「業主（股東）往來」）" : "收到哪裡（還沒收款選「應收帳款」）";

    private bool IsTaxInclusive => _workspace.Documents.IsTaxInclusive(ToInput(amount: 0, tax: 0));

    /// <summary>儲存。欄位有問題時丟出 <see cref="UserErrorException"/>，已輸入的內容不變。</summary>
    public (string Id, IReadOnlyList<string> Warnings) Save() => _workspace.Documents.Save(
        Id, ToInput(HasAmount ? InputText.Amount(Amount, AmountLabel) : 0, HasTaxBox ? InputText.Amount(Tax, "稅額") : 0));

    /// <summary>重新讀取可以選的科目，保留已經選取的。</summary>
    public void ReloadChoices() => LoadChoices(Purpose?.Id ?? "", Settlement?.Id ?? "");

    private void LoadChoices(string purposeId, string settlementId)
    {
        var accounts = _workspace.Documents.Accounts(SelectedType.Code, purposeId, settlementId);
        (PurposeChoices, SettlementChoices) = (accounts.Purposes, accounts.Settlements);
        Purpose = PurposeChoices.FirstOrDefault(item => item.Id == purposeId);
        Settlement = SettlementChoices.FirstOrDefault(item => item.Id == settlementId);
    }

    partial void OnSelectedTypeChanged(DocumentTypeItem value)
    {
        var treatment = Treatment?.Code;
        TreatmentChoices = DocumentService.Treatments(value.Code);
        Treatment = TreatmentChoices.FirstOrDefault(choice => choice.Code == treatment) ?? TreatmentChoices[0];
        if (!_isLoading)
        {
            ReloadChoices();
            ReloadPeriods();
            SuggestClassification();
            Recalculate();
        }
    }

    partial void OnDateChanged(DateTime? value)
    {
        ReloadPeriods();
        Recalculate();
    }

    partial void OnTreatmentChanged(Choice? value) => Recalculate();

    partial void OnAmountChanged(string value) => Recalculate();

    partial void OnNumberChanged(string value) => Recalculate();

    partial void OnNonDeductibleChanged(Choice? value) => Recalculate();

    partial void OnPurposeChanged(AccountItem? value) => Recalculate();

    partial void OnSettlementChanged(AccountItem? value) => Recalculate();

    partial void OnCounterpartTaxIdChanged(string value)
    {
        SuggestClassification();
        Recalculate();
    }

    partial void OnCounterpartNameChanged(string value) => SuggestClassification();

    partial void OnTaxChanged(string value)
    {
        if (!_isLoading)
        {
            _isTaxManual = value.Trim().Length > 0;
            Recalculate();
        }
    }

    /// <summary>還沒選科目時，帶入同一對象上次的分類。</summary>
    private void SuggestClassification()
    {
        if (_isLoading || Purpose is not null || Settlement is not null || CounterpartTaxId.Trim().Length is not (0 or 8))
        {
            return;
        }

        var suggested = _workspace.Documents.SuggestClassification(ToInput(amount: 0, tax: 0));
        if (suggested.AccountId.Length > 0)
        {
            Purpose = PurposeChoices.FirstOrDefault(item => item.Id == suggested.AccountId);
            Settlement = SettlementChoices.FirstOrDefault(item => item.Id == suggested.SettlementAccountId);
            CounterpartName = suggested.CounterpartName;
            NonDeductible = NonDeductibleChoices.Single(choice => choice.Code == suggested.NonDeductible);
        }
    }

    /// <summary>更新自動計算的稅額、顯示的欄位與分錄預覽。</summary>
    private void Recalculate()
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;
        var amount = InputText.TryAmount(Amount, out var parsed) ? parsed : 0;
        if (!_isTaxManual)
        {
            Tax = InputText.OrBlank(_workspace.Documents.SuggestTax(ToInput(amount, tax: 0)));
        }

        _isLoading = false;
        var tax = HasTaxBox && InputText.TryAmount(Tax, out var parsedTax) ? parsedTax : 0;
        Preview =
        [
            .. _workspace.Documents.PreviewLines(ToInput(amount, tax)).Select(line =>
                new LineDisplay(line.AccountName, InputText.OrBlank(line.Debit), InputText.OrBlank(line.Credit), line.Memo)),
        ];
        foreach (var name in new[]
        {
            nameof(HasAmount), nameof(HasTreatment), nameof(HasTaxBox), nameof(HasCustoms), nameof(HasDeduction), nameof(HasRange), nameof(HasTaxId),
            nameof(TaxIdLabel), nameof(AmountLabel),
        })
        {
            OnPropertyChanged(name);
        }
    }

    private void ReloadPeriods()
    {
        // 沒有特別選期別時，要跟著憑證日期改變；特別延後申報的則保留
        var selected = FilingPeriod?.Code == PeriodChoices.FirstOrDefault()?.Code ? null : FilingPeriod?.Code;
        var month = InputText.Date(Date)?.ToString("yyyy-MM") ?? _month;
        PeriodChoices = month.Length > 0 && !IsFiled ? _workspace.Documents.FilingPeriodChoices(SelectedType.Code, month) : [];
        FilingPeriod = PeriodChoices.FirstOrDefault(choice => choice.Code == selected) ?? PeriodChoices.FirstOrDefault();
    }

    private DocumentInput ToInput(decimal amount, decimal tax) => IsLocked
        ? _original with { CounterpartName = CounterpartName, FilingPeriod = FilingPeriod?.Code ?? _original.FilingPeriod, Description = Description }
        : new DocumentInput
        {
            Type = SelectedType.Code,
            Number = Number,
            NumberEnd = HasRange ? NumberEnd : "",
            IssuedOn = InputText.Date(Date),
            Month = _month,
            FilingPeriod = FilingPeriod?.Code ?? "",
            CounterpartTaxId = HasTaxId ? CounterpartTaxId : "",
            CounterpartName = CounterpartName,
            Amount = amount,
            Tax = tax,
            Treatment = Treatment?.Code ?? "Taxable",
            Customs = Customs?.Code ?? "",
            IsFixedAsset = IsFixedAsset,
            NonDeductible = HasDeduction ? NonDeductible?.Code ?? "" : "",
            Description = Description,
            AccountId = Purpose?.Id ?? "",
            SettlementAccountId = Settlement?.Id ?? "",
        };
}
