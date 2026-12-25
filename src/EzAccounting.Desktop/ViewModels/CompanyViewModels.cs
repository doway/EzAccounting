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

    /// <summary>設定完成後，帳務開始日只能看。</summary>
    public bool CanEditOpenedOn { get; init; }

    public void Load(CompanyInput input) =>
        (Name, OpenedOn, BusinessTaxId, TaxRegistrationNumber, Representative, Address, EstablishedOn) =
        (input.Name, InputText.Date(input.OpenedOn), input.BusinessTaxId, input.TaxRegistrationNumber,
            input.Representative, input.Address, InputText.Date(input.EstablishedOn));

    public CompanyInput ToInput() => new()
    {
        Name = Name,
        OpenedOn = InputText.Date(OpenedOn),
        BusinessTaxId = BusinessTaxId,
        TaxRegistrationNumber = TaxRegistrationNumber,
        Representative = Representative,
        Address = Address,
        EstablishedOn = InputText.Date(EstablishedOn),
    };
}

/// <summary>第一次使用時的設定引導。</summary>
public sealed partial class SetupViewModel(Workspace workspace, Action completed) : PageViewModel
{
    public override string Title => "開始使用 EzAccounting";

    public CompanyForm Form { get; } = new() { CanEditOpenedOn = true, OpenedOn = InputText.Date(workspace.Vouchers.Today) };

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

public sealed partial class CompanyViewModel(Workspace workspace, DataInfo data) : PageViewModel
{
    public override string Title => "公司";

    public DataInfo Data { get; } = data;

    public string AppVersion => DataInfo.AppVersion;

    public CompanyForm Form { get; } = new();

    [ObservableProperty]
    public partial string? FolderMessage { get; set; }

    public override void Refresh() => Try(() => Form.Load(workspace.Company.Find()!));

    [RelayCommand]
    private void Save() => Try(() => workspace.Company.Update(Form.ToInput()), "已儲存公司資料。");
}
