using EzAccounting.Core;
using EzAccounting.Data;

namespace EzAccounting.Application;

/// <summary>公司資料。沒有值的文字一律是空字串。</summary>
public sealed record CompanyInput
{
    public string Name { get; init; } = "";

    public DateOnly? OpenedOn { get; init; }

    public string BusinessTaxId { get; init; } = "";

    public string TaxRegistrationNumber { get; init; } = "";

    public string Representative { get; init; } = "";

    public string Address { get; init; } = "";

    public DateOnly? EstablishedOn { get; init; }
}

public sealed class CompanyService
{
    private readonly Ledger _ledger;
    private readonly TimeProvider _timeProvider;

    internal CompanyService(Ledger ledger, TimeProvider timeProvider)
    {
        _ledger = ledger;
        _timeProvider = timeProvider;
    }

    /// <returns>尚未設定時為 null。</returns>
    public CompanyInput? Find() => UserErrorException.Translate(_ledger.Company.Find) is { } profile
        ? new CompanyInput
        {
            Name = profile.Name,
            OpenedOn = profile.OpenedOn,
            BusinessTaxId = profile.BusinessTaxId ?? "",
            TaxRegistrationNumber = profile.TaxRegistrationNumber ?? "",
            Representative = profile.Representative,
            Address = profile.Address,
            EstablishedOn = profile.EstablishedOn,
        }
        : null;

    /// <param name="capital">開業資本額，沒有時為 0。</param>
    public void SetUp(CompanyInput input, decimal capital)
    {
        if (capital < 0 || decimal.Round(capital, 2) != capital)
        {
            throw new UserErrorException("資本額不能是負數，最多兩位小數。");
        }

        var profile = Validate(input);
        UserErrorException.Translate(() => _ledger.Company.SetUp(profile, capital));
    }

    public void Update(CompanyInput input)
    {
        var profile = Validate(input);
        UserErrorException.Translate(() => _ledger.Company.Update(profile));
    }

    private CompanyProfile Validate(CompanyInput input)
    {
        var name = input.Name.Trim();
        var taxId = input.BusinessTaxId.Trim();
        var registration = input.TaxRegistrationNumber.Trim();
        if (name.Length == 0)
        {
            throw new UserErrorException("請填寫公司名稱。");
        }

        if (input.OpenedOn is not { } openedOn)
        {
            throw new UserErrorException("請選擇帳務開始日。");
        }

        if (openedOn > TaiwanDate.Today(_timeProvider))
        {
            throw new UserErrorException("帳務開始日不能晚於今天。");
        }

        if (taxId.Length > 0 && !BusinessTaxId.IsValid(taxId))
        {
            throw new UserErrorException("統一編號不正確，請確認是否為 8 位數字。還沒有統一編號時可以留空。");
        }

        if (registration.Length > 0 && (registration.Length != 9 || !registration.All(char.IsAsciiDigit)))
        {
            throw new UserErrorException("稅籍編號必須是 9 位數字。還沒有稅籍編號時可以留空。");
        }

        return new CompanyProfile(
            name, openedOn, taxId.Length > 0 ? taxId : null, registration.Length > 0 ? registration : null,
            input.Representative.Trim(), input.Address.Trim(), input.EstablishedOn);
    }
}
