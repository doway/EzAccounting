using EzAccounting.Core;
using EzAccounting.Data;

namespace EzAccounting.Application;

/// <param name="IsSystem">程式需要的科目，不能刪除或停用。</param>
public sealed record AccountItem(string Id, string Code, string Name, string TypeName, bool IsActive, bool IsUsed, bool IsSystem)
{
    public string Display => $"{Code} {Name}";

    public bool CanDelete => !IsUsed && !IsSystem;

    public bool CanToggle => !IsSystem;
}

public sealed record AccountTypeOption(string Value, string Name);

public sealed class AccountService
{
    private static readonly IReadOnlyDictionary<AccountType, string> TypeNames = new Dictionary<AccountType, string>
    {
        [AccountType.Asset] = "資產",
        [AccountType.Liability] = "負債",
        [AccountType.Equity] = "權益",
        [AccountType.Revenue] = "營業收入",
        [AccountType.Cost] = "營業成本",
        [AccountType.Expense] = "營業費用",
        [AccountType.NonOperatingIncome] = "營業外收入",
        [AccountType.NonOperatingExpense] = "營業外支出",
        [AccountType.IncomeTax] = "所得稅",
    };

    private readonly Ledger _ledger;

    internal AccountService(Ledger ledger) => _ledger = ledger;

    public IReadOnlyList<AccountTypeOption> Types { get; } =
        [.. TypeNames.Select(pair => new AccountTypeOption(pair.Key.ToString(), pair.Value))];

    public IReadOnlyList<AccountItem> List() => UserErrorException.Translate(() => _ledger.Accounts.List().Select(ToItem).ToList());

    public void Add(string code, string name, string type)
    {
        var (validCode, validName) = Validate(code, name);
        if (!Enum.TryParse<AccountType>(type, out var accountType))
        {
            throw new UserErrorException("請選擇科目類別。");
        }

        UserErrorException.Translate(() => _ledger.Accounts.Add(validCode, validName, accountType));
    }

    public void Rename(string id, string name) => Change(id, account => account with { Name = Validate(account.Code, name).Name });

    public void SetActive(string id, bool isActive) => Change(id, account => account.Role is not null && !isActive
        ? throw new UserErrorException("這是程式需要的科目，不能停用。")
        : account with { IsActive = isActive });

    public void Delete(string id) => UserErrorException.Translate(() => _ledger.Accounts.Delete(Ulid.Parse(id)));

    internal static AccountItem ToItem(AccountUsage usage) => new(
        usage.Account.Id.ToString(), usage.Account.Code, usage.Account.Name, TypeNames[usage.Account.Type],
        usage.Account.IsActive, usage.IsUsed, usage.Account.Role is not null);

    private void Change(string id, Func<Account, Account> change) => UserErrorException.Translate(() =>
    {
        var key = Ulid.Parse(id);
        var account = _ledger.Accounts.List().Select(usage => usage.Account).FirstOrDefault(account => account.Id == key)
            ?? throw new AccountingException(AccountingError.AccountMissing);
        var changed = change(account);
        _ledger.Accounts.Update(changed.Id, changed.Code, changed.Name, changed.Type, changed.IsActive);
    });

    private static (string Code, string Name) Validate(string code, string name)
    {
        code = code.Trim();
        name = name.Trim();
        if (code.Length == 0 || !code.All(char.IsAsciiDigit))
        {
            throw new UserErrorException("科目編號只能用數字。");
        }

        return name.Length > 0 ? (code, name) : throw new UserErrorException("請填寫科目名稱。");
    }
}
