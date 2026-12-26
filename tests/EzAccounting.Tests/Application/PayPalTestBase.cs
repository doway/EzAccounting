using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Tests.Data;
using EzAccounting.Tests.Tax;
using static EzAccounting.Tests.Application.PayPalSample;

namespace EzAccounting.Tests.Application;

/// <summary>已設定公司的帳本，以及匯入、開立憑證與入帳的共用步驟。帳務從 2026-09-01 開始。</summary>
public abstract class PayPalTestBase : IDisposable
{
    internal TestDirectory Folder { get; } = new();
    protected TestClock Clock { get; } = new("2026-11-05 09:00");
    protected string DatabasePath { get; }
    protected Workspace Workspace { get; }
    private int _files;

    protected PayPalTestBase()
    {
        DatabasePath = new DatabaseInitializer(Folder.Path).Initialize().DatabasePath;
        Workspace = new Workspace(DatabasePath, Clock);
        Workspace.Company.SetUp(
            new CompanyInput
            {
                Name = "測試有限公司", OpenedOn = new DateOnly(2026, 9, 1), BusinessTaxId = Documents.Company, TaxRegistrationNumber = "420127777",
                Representative = "負責人", County = "H", FilerName = "測試", PhoneArea = "02", Phone = "1234-5678",
            },
            0);
    }

    protected PayPalService Service => Workspace.PayPal;

    public void Dispose()
    {
        Folder.Dispose();
        GC.SuppressFinalize(this);
    }

    protected static Dictionary<string, string> Conversion(string code, string gross, string currency, string date = "09/25/2026") =>
        Row(code, date, gross, ("Currency", currency), ("Type", "General Currency Conversion"));

    protected static PayPalEntry Rate(decimal rate) => new() { Rate = rate, RateSource = "某銀行" };

    protected string AccountId(string code) => Workspace.Accounts.List().Single(account => account.Code == code).Id;

    protected string Id(string code) => new Ledger(DatabasePath, Clock).PayPal.List().Single(item => item.Transaction.Code == code).Id.ToString();

    protected string Write(params Dictionary<string, string>[] rows)
    {
        var path = Folder.File($"{++_files}.csv");
        File.WriteAllBytes(path, Build(rows));
        return path;
    }

    protected PayPalImportPreview Preview(params Dictionary<string, string>[] rows) => Service.PreviewImport(Write(rows), "MonthFirst");

    /// <returns>第一筆的識別碼。</returns>
    protected string Import(params Dictionary<string, string>[] rows)
    {
        var preview = Preview(rows);
        Assert.Equal(rows.Length, preview.NewCount);
        Service.Import(preview);
        return Id(rows[0]["Transaction ID"]);
    }

    protected string Invoice(string number, decimal foreign, decimal rate, string settlement = "1191", decimal amount = 0, bool post = true)
    {
        var id = Workspace.Documents.Save(null, new DocumentInput
        {
            Type = "35", Number = number, IssuedOn = new DateOnly(2026, 9, 10), Amount = amount, CounterpartName = "Example Studio",
            Currency = foreign > 0 ? "USD" : "", ForeignAmount = foreign, ExchangeRate = rate, RateSource = "某銀行",
            AccountId = AccountId("4121"), SettlementAccountId = AccountId(settlement),
        }).Id;
        Assert.Equal(post ? 1 : 0, post ? Workspace.Documents.PostDrafts([id]) : 0);
        return id;
    }

    /// <summary>9 月 20 日收到一筆已對應憑證的美元。</summary>
    protected string Fund(decimal amount, decimal rate)
    {
        var id = Import(Row("FUND", "09/20/2026", $"{amount}.00"));
        Pay("FUND", Invoice("ZZ12345678", amount, rate), rate);
        return id;
    }

    protected PayPalPostingPreview Pay(string code, string document, decimal rate) => Post(code, Rate(rate) with { DocumentId = document });

    /// <summary>入帳並確認和預覽相同。</summary>
    protected PayPalPostingPreview Post(string codeOrId, PayPalEntry entry)
    {
        var id = codeOrId.Length == 26 ? codeOrId : Id(codeOrId);
        var preview = Service.Preview(id, entry);
        var number = Service.Post(id, entry);
        var detail = Service.Get(id);
        Assert.Equal(number, detail.Item.VoucherNumber);
        var voucher = Workspace.Vouchers.Get(detail.VoucherId!);
        Assert.Equal((preview.Date, preview.Description), (voucher.Date, voucher.Description));
        Assert.Equal(preview.Lines.Select(line => (line.AccountName, line.Debit, line.Credit, line.Memo)), voucher.Lines.Select(line => (line.AccountName, line.Debit, line.Credit, line.Memo)));
        return preview;
    }

    protected void AssertBalanced() => Assert.All(Service.Balances(), balance => Assert.Equal(0, balance.Difference));
}
