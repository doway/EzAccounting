using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>公司資料的輸入欄位，設定引導與公司頁面共用。</summary>
public sealed partial class CompanyForm : ObservableObject
{
    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial DateTime? OpenedOn { get; set; }

    [ObservableProperty]
    public partial string BusinessTaxId { get; set; } = "";

    [ObservableProperty]
    public partial string TaxRegistrationNumber { get; set; } = "";

    [ObservableProperty]
    public partial string Representative { get; set; } = "";

    [ObservableProperty]
    public partial string Address { get; set; } = "";

    [ObservableProperty]
    public partial DateTime? EstablishedOn { get; set; }

    // 營業稅申報人，第一次設定時不必填

    [ObservableProperty]
    public partial Choice? County { get; set; }

    [ObservableProperty]
    public partial string FilerName { get; set; } = "";

    [ObservableProperty]
    public partial string PhoneArea { get; set; } = "";

    [ObservableProperty]
    public partial string Phone { get; set; } = "";

    [ObservableProperty]
    public partial string PhoneExtension { get; set; } = "";

    public static IReadOnlyList<Choice> Counties => CompanyService.Counties;

    /// <summary>第一次設定時為 true；之後帳務開始日只能看，並顯示申報人欄位。</summary>
    public bool IsSetup { get; init; }

    public void Load(CompanyInput input)
    {
        (Name, OpenedOn, BusinessTaxId, TaxRegistrationNumber, Representative, Address, EstablishedOn) =
        (input.Name, InputText.Date(input.OpenedOn), input.BusinessTaxId, input.TaxRegistrationNumber,
            input.Representative, input.Address, InputText.Date(input.EstablishedOn));
        (County, FilerName, PhoneArea, Phone, PhoneExtension) =
            (Counties.First(county => county.Code == input.County), input.FilerName, input.PhoneArea, input.Phone, input.PhoneExtension);
    }

    public CompanyInput ToInput() => new()
    {
        Name = Name,
        OpenedOn = InputText.Date(OpenedOn),
        BusinessTaxId = BusinessTaxId,
        TaxRegistrationNumber = TaxRegistrationNumber,
        Representative = Representative,
        Address = Address,
        EstablishedOn = InputText.Date(EstablishedOn),
        County = County?.Code ?? "",
        FilerName = FilerName,
        PhoneArea = PhoneArea,
        Phone = Phone,
        PhoneExtension = PhoneExtension,
    };
}

/// <summary>第一次使用時的設定引導。</summary>
public sealed partial class SetupViewModel(Workspace workspace, RestoreViewModel restore, Action completed) : PageViewModel
{
    public override string Title => "開始使用 EzAccounting";

    public HostSystem Host => workspace.Host;

    /// <summary>換新電腦時不必重新設定。</summary>
    public RestoreViewModel Restore { get; } = restore;

    public CompanyForm Form { get; } = new() { IsSetup = true, OpenedOn = InputText.Date(workspace.Vouchers.Today) };

    [ObservableProperty]
    public partial string Capital { get; set; } = "";

    [RelayCommand]
    private void Finish()
    {
        if (Try(() => workspace.Company.SetUp(Form.ToInput(), InputText.Amount(Capital, "資本額"))))
        {
            completed();
        }
    }
}

public sealed partial class CompanyViewModel(Workspace workspace, DataInfo data, AppearanceViewModel appearance) : PageViewModel
{
    public override string Title => "公司";

    public DataInfo Data { get; } = data;

    public AppearanceViewModel Appearance { get; } = appearance;

    public string AppVersion => DataInfo.AppVersion;

    public CompanyForm Form { get; } = new();

    [ObservableProperty]
    public partial string? FolderMessage { get; set; }

    public override void Refresh() => Try(() => Form.Load(workspace.Company.Find()!));

    [RelayCommand]
    private void Save() => Try(() => workspace.Company.Update(Form.ToInput()), "已儲存公司資料。");
}
