using EzAccounting.Application;
using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tests.Data;

namespace EzAccounting.Tests.Application;

/// <summary>介面使用的服務。使用真正的資料庫，今天固定為 2026-03-10。</summary>
public sealed class WorkspaceTests : IDisposable
{
    private readonly TestDirectory _directory = new();
    private readonly Workspace _workspace;

    public WorkspaceTests()
    {
        var ready = new DatabaseInitializer(_directory.Path).Initialize();
        _workspace = new Workspace(ready.DatabasePath, new TestClock("2026-03-10 09:00"));
    }

    public void Dispose() => _directory.Dispose();

    public static TheoryData<AccountingError> AccountingErrors => [.. Enum.GetValues<AccountingError>()];

    public static TheoryData<StorageError> StorageErrors => [.. Enum.GetValues<StorageError>()];

    [Theory]
    [MemberData(nameof(AccountingErrors))]
    public void 每一種會計錯誤都有中文說明(AccountingError error) =>
        Assert.Matches(@"\p{IsCJKUnifiedIdeographs}.*[。]$", UserErrorException.Describe(error, "1"));

    [Theory]
    [MemberData(nameof(StorageErrors))]
    public void 每一種儲存錯誤都有中文說明(StorageError error) =>
        Assert.Matches(@"\p{IsCJKUnifiedIdeographs}.*[。]$", UserErrorException.Describe(error));

    [Theory]
    [InlineData("", "", "", "公司名稱")]
    [InlineData("測試", "12345678", "", "統一編號")]
    [InlineData("測試", "1234567", "", "統一編號")]
    [InlineData("測試", "", "12345678", "稅籍編號")]
    [InlineData("測試", "", "12345678A", "稅籍編號")]
    public void 公司資料不正確時說明是哪一欄而且不儲存(string name, string taxId, string registration, string expected)
    {
        var error = Assert.Throws<UserErrorException>(() => _workspace.Company.SetUp(
            new CompanyInput { Name = name, OpenedOn = new DateOnly(2026, 1, 15), BusinessTaxId = taxId, TaxRegistrationNumber = registration }, 0));

        Assert.Contains(expected, error.Message);
        Assert.Null(_workspace.Company.Find());
    }

    [Fact]
    public void 帳務開始日必填而且不能是未來()
    {
        Assert.Contains("帳務開始日", Assert.Throws<UserErrorException>(() => _workspace.Company.SetUp(new CompanyInput { Name = "測試" }, 0)).Message);
        Assert.Contains("今天", Assert.Throws<UserErrorException>(() => _workspace.Company.SetUp(
            new CompanyInput { Name = "測試", OpenedOn = new DateOnly(2026, 3, 11) }, 0)).Message);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("0.001")]
    public void 資本額不正確時不建立公司(string capital)
    {
        Assert.Throws<UserErrorException>(() => SetUp(decimal.Parse(capital, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Null(_workspace.Company.Find());
    }

    [Fact]
    public void 公司資料可以補填而且空白欄位維持空字串()
    {
        SetUp();
        var company = _workspace.Company.Find()!;
        Assert.Equal(("", "", ""), (company.BusinessTaxId, company.TaxRegistrationNumber, company.Address));

        _workspace.Company.Update(company with { BusinessTaxId = "04595257", TaxRegistrationNumber = "123456789", Address = " 臺北市 " });

        company = _workspace.Company.Find()!;
        Assert.Equal(("04595257", "123456789", "臺北市"), (company.BusinessTaxId, company.TaxRegistrationNumber, company.Address));
    }

    [Theory]
    [InlineData(EntryMode.Income, "4121", "1113", "收入")]
    [InlineData(EntryMode.Expense, "2393", "6113", "支出")]
    [InlineData(EntryMode.Transfer, "1113", "1111", "轉帳")]
    public void 簡易輸入的借方是錢的去處而貸方是來源(EntryMode mode, string from, string to, string kindName)
    {
        SetUp();
        var choices = _workspace.Vouchers.Choices(mode);
        var fromItem = choices.From.Single(item => item.Code == from);
        var toItem = choices.To.Single(item => item.Code == to);

        var id = Save(mode, VoucherService.BuildSimple(mode, 1050.5m, fromItem.Id, toItem.Id));
        var number = _workspace.Vouchers.Post(id);

        var detail = _workspace.Vouchers.Get(id);
        Assert.Equal((number, kindName, (EntryMode?)mode), (detail.Number, detail.KindName, detail.Mode));
        Assert.Equal(
            [(toItem.Display, 1050.5m, 0m), (fromItem.Display, 0m, 1050.5m)],
            detail.Lines.Select(line => (line.AccountName, line.Debit, line.Credit)));
    }

    [Fact]
    public void 停用的科目不出現在選項()
    {
        SetUp();
        var account = _workspace.Accounts.List().Single(item => item.Code == "6113");
        Assert.Contains(_workspace.Vouchers.Choices(EntryMode.Expense).To, item => item.Id == account.Id);

        _workspace.Accounts.SetActive(account.Id, false);

        Assert.DoesNotContain(_workspace.Vouchers.Choices(EntryMode.Expense).To, item => item.Id == account.Id);
        Assert.DoesNotContain(_workspace.Vouchers.Choices(EntryMode.General).To, item => item.Id == account.Id);
    }

    [Fact]
    public void 存成草稿後才停用的科目不能過帳但已過帳的仍可沖銷()
    {
        SetUp();
        var choices = _workspace.Vouchers.Choices(EntryMode.Expense);
        var (from, to) = (choices.From.Single(item => item.Code == "1113"), choices.To.Single(item => item.Code == "6113"));
        var posted = Save(EntryMode.Expense, VoucherService.BuildSimple(EntryMode.Expense, 5, from.Id, to.Id));
        _workspace.Vouchers.Post(posted);
        var draft = Save(EntryMode.Expense, VoucherService.BuildSimple(EntryMode.Expense, 5, from.Id, to.Id));
        _workspace.Accounts.SetActive(to.Id, false);

        Assert.Contains("已停用", Assert.Throws<UserErrorException>(() => _workspace.Vouchers.Post(draft)).Message);
        _workspace.Vouchers.Reverse(posted, new DateOnly(2026, 3, 10));
    }

    [Fact]
    public void 程式需要的科目不能停用或刪除()
    {
        SetUp();
        var bank = _workspace.Accounts.List().Single(item => item.Code == "1113");

        Assert.False(bank.CanDelete || bank.CanToggle);
        Assert.Contains("不能停用", Assert.Throws<UserErrorException>(() => _workspace.Accounts.SetActive(bank.Id, false)).Message);
        Assert.Contains("不能刪除", Assert.Throws<UserErrorException>(() => _workspace.Accounts.Delete(bank.Id)).Message);
    }

    [Theory]
    [InlineData("61A", "名稱", "Expense", "數字")]
    [InlineData("611301", " ", "Expense", "名稱")]
    [InlineData("611301", "名稱", "", "類別")]
    [InlineData("1113", "名稱", "Asset", "相同編號")]
    public void 新增科目的內容不正確時說明原因(string code, string name, string type, string expected)
    {
        SetUp();
        Assert.Contains(expected, Assert.Throws<UserErrorException>(() => _workspace.Accounts.Add(code, name, type)).Message);
    }

    [Fact]
    public void 沖銷後兩張傳票互相連結()
    {
        SetUp(100);
        var original = Assert.Single(_workspace.Vouchers.List());

        var reversal = _workspace.Vouchers.Get(_workspace.Vouchers.Reverse(original.Id, new DateOnly(2026, 3, 10)));

        Assert.Equal((original.Number, null, false), (reversal.ReversesNumber, reversal.Mode, reversal.CanReverse));
        Assert.Equal(reversal.Number, _workspace.Vouchers.Get(original.Id).ReversedByNumber);
        Assert.Equal("已沖銷", _workspace.Vouchers.List().Single(item => item.Id == original.Id).StatusName);
        Assert.StartsWith($"沖銷 {original.Number}：", reversal.Description);
    }

    [Fact]
    public void 只有最早而且已經結束的月份可以關帳()
    {
        SetUp();
        Assert.Equal(["2026-01"], Closable());

        Assert.True(File.Exists(_workspace.Periods.Close("2026-01")));
        Assert.Equal(["2026-02"], Closable());

        _workspace.Periods.Close("2026-02");
        Assert.Empty(Closable());
        Assert.Contains("還沒結束", Assert.Throws<UserErrorException>(() => _workspace.Periods.Close("2026-03")).Message);

        IEnumerable<string> Closable() => _workspace.Periods.List().Where(item => item.CanClose).Select(item => item.Month);
    }

    [Fact]
    public void 有草稿時不能關帳並說明張數()
    {
        SetUp();
        Save(EntryMode.General, [], new DateOnly(2026, 1, 20));

        Assert.Contains("1 張草稿", Assert.Throws<UserErrorException>(() => _workspace.Periods.Close("2026-01")).Message);
    }

    private void SetUp(decimal capital = 0) =>
        _workspace.Company.SetUp(new CompanyInput { Name = "測試有限公司", OpenedOn = new DateOnly(2026, 1, 15) }, capital);

    private string Save(EntryMode mode, IReadOnlyList<LineInput> lines, DateOnly? date = null) =>
        _workspace.Vouchers.SaveDraft(null, new VoucherInput(mode, date ?? new DateOnly(2026, 3, 10), "測試", lines));
}
