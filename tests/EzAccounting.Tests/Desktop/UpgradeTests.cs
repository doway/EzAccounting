using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Desktop;
using EzAccounting.Tests.Application;
using EzAccounting.Tests.Rules;
using EzAccounting.Tests.Tax;
using Microsoft.Data.Sqlite;

namespace EzAccounting.Tests.Desktop;

/// <summary>
/// 用過去版本實際建立的資料庫升級。測試檔的內容是假資料：
/// 0.2.0 是資本 100,000、4 張已過帳的支出（其中 1 張已沖銷）、1 張草稿；
/// 0.3.0 是資本 100,000、3 張已過帳的憑證（含固定資產 60,000）、1 張草稿、1 張已移除；
/// 0.4.0 是 2026-07-01 開始記帳，7–8 月已申報（退稅 3,000），9–10 月已產生申報檔並有 1 個附件，2026-07 已關帳；
/// 0.7.0 是把 0.4.0 升級後，附上 7–8 月的收執聯、9–10 月標示已申報，12 月有 1 張已過帳的支出與 1 張草稿。
/// 前兩個的 2026-01 都已關帳。
/// </summary>
public sealed class UpgradeTests() : WindowTest("2026-03-20 09:00")
{
    [AvaloniaFact]
    public async Task 從0_2_0升級後可以輸入憑證()
    {
        var window = await UpgradeAsync("0.2.0");
        var vouchers = Page<VouchersViewModel>(window);
        Assert.Equal(7, vouchers.Items.Count);
        vouchers.Selected = vouchers.Items.Single(row => row.Item.Number == "2026-0005");
        Settle(window);
        Assert.Equal("已被 2026-0006 沖銷", vouchers.DetailLinks);

        var shell = Shell(window);
        var documents = shell.Pages.OfType<DocumentsViewModel>().Single();
        shell.SelectedPage = documents;
        Settle(window);
        Click(window, "NewDocumentButton");
        documents.Editor!.Date = new DateTime(2026, 2, 10);
        Type(window, "NumberBox", "AB12345678");
        Type(window, "CounterpartTaxIdBox", Documents.Other);
        Type(window, "DocumentAmountBox", "1000");
        Choose(window, "PurposeBox", "6113 文具用品");
        Choose(window, "SettlementBox", "1113 銀行存款");
        Click(window, "SaveDocumentButton");
        Click(window, "PostDocumentButton");
        Assert.Equal("傳票 2026-0007", Find<TextBlock>(window, "DocumentVoucher").Text);
    }

    [AvaloniaFact]
    public async Task 從0_3_0升級後可以申報營業稅()
    {
        var window = await UpgradeAsync("0.3.0");
        var workspace = OpenWorkspace();
        workspace.Company.Update(workspace.Company.Find()! with { County = "H", PhoneArea = "02", Phone = "12345678" });
        workspace.Documents.PostDrafts(workspace.Documents.List().Select(item => item.Id));

        var shell = Shell(window);
        var page = shell.Pages.OfType<VatReturnViewModel>().Single();
        shell.SelectedPage = page;
        Settle(window);

        // 沒有銷項；進項稅額 3,000（固定資產）＋100＋50
        Assert.Equal("可退稅 3,000 元，留抵 150 元", Find<TextBlock>(window, "VatResult").Text);
        page.Generate(Path.Combine(DataDirectory, "輸出"));
        Settle(window);
        Click(window, "MarkFiledButton");
        Click(window, "ConfirmButton");
        Assert.StartsWith("已申報（2026-03-20），結轉傳票 2026-", Find<TextBlock>(window, "VatStatus").Text);
        Assert.Equal("應收營業稅退稅款", workspace.Accounts.List().Single(account => account.Code == "1216").Name);
    }

    [AvaloniaFact]
    public async Task 從0_4_0升級後可以使用申報引導()
    {
        Now = "2026-11-20 09:00";
        var window = await UpgradeAsync("0.4.0");
        var home = Shell(window).Pages.OfType<HomeViewModel>().Single();
        Shell(window).SelectedPage = home;
        Settle(window);
        Assert.Equal(("vat:2026-10", "已逾期 4 天，已產生申報檔"), (home.Selected!.Item.Id, home.Selected.Item.StatusText));

        home.Selected = home.Items.Single(row => row.Item.Id == "vat:2026-08");
        Settle(window);
        Assert.Equal("已申報，還差：收執聯、關帳", home.Selected.Item.StatusText);
        var receipt = Path.Combine(DataDirectory, "收執聯.pdf");
        await File.WriteAllTextAsync(receipt, "收件編號", TestContext.Current.CancellationToken);
        home.Receipts!.Add([receipt]);
        Settle(window);
        Assert.Equal("已申報，還差：關帳", home.Selected.Item.StatusText);

        // 舊的憑證附件仍屬於原來的憑證
        var documents = OpenWorkspace().Documents;
        Assert.Equal("invoice.pdf", Assert.Single(documents.List("2026-10"), item => item.AttachmentCount > 0) is { } item ? documents.Get(item.Id).Attachments[0].FileName : null);
    }

    [AvaloniaTheory]
    [InlineData("0.2.0", "2026-03-20", "2026-03-10")]
    [InlineData("0.3.0", "2026-03-20", "2026-03-10")]
    [InlineData("0.4.0", "2026-11-20", "2026-11-10")]
    [InlineData("0.7.0", "2026-12-20", "2026-12-10")]
    public async Task 每個舊版本升級後都可以使用外幣憑證與PayPal(string version, string today, string date)
    {
        Now = $"{today} 09:00";
        var window = await UpgradeAsync(version);
        var workspace = OpenWorkspace();
        Assert.All(workspace.Documents.List(), item => Assert.Equal("", workspace.Documents.Get(item.Id).Input.Currency));
        Assert.Empty(workspace.PayPal.Balances());
        string AccountId(string code) => workspace.Accounts.List().Single(account => account.Code == code).Id;

        var path = Path.Combine(DataDirectory, "明細.csv");
        await File.WriteAllBytesAsync(path, PayPalSample.Build(PayPalSample.Row("T1", date, "100.00", ("Fee", "-4.40"), ("Net", "95.60"), ("Balance", "95.60"))), TestContext.Current.CancellationToken);
        workspace.PayPal.Import(workspace.PayPal.PreviewImport(path));
        var receipt = Assert.Single(workspace.PayPal.List());
        var document = workspace.Documents.Save(null, workspace.PayPal.PrefillDocument(receipt.Id) with { Number = "AB12345678", ExchangeRate = 32, RateSource = "某銀行" }).Id;
        workspace.Documents.PostDrafts([document]);
        workspace.PayPal.Post(receipt.Id, new PayPalEntry { DocumentId = document, Rate = 33, RateSource = "某銀行" });

        var balance = Assert.Single(workspace.PayPal.Balances());
        Assert.Equal((95.60m, 95.60m * 33, 0m), (balance.Book, balance.BookTwd, balance.Difference));
        Assert.Equal(AccountId("1116"), workspace.Accounts.List().Single(account => account.Name == "PayPal（USD）").Id);
        var page = Shell(window).Pages.OfType<PayPalViewModel>().Single();
        Shell(window).SelectedPage = page;
        Settle(window);
        Assert.Equal("和 PayPal 一致", Assert.Single(page.Balances).Result);
    }

    /// <summary>開啟舊資料庫，並確認原有的每一欄都沒有改變。</summary>
    private async Task<MainWindow> UpgradeAsync(string version)
    {
        var database = Path.Combine(DataDirectory, "ezaccounting.db");
        File.Copy(Path.Combine(RepositoryFiles.Root, "tests/EzAccounting.Tests/Data", $"ezaccounting-{version}.db"), database);
        var queries = Queries(database);
        var before = Dump(database, queries);

        var window = await OpenAsync(setUp: false);

        Assert.True(Find<SelectableTextBlock>(window, "BackupText").IsVisible);
        Assert.Equal(before, Dump(Shell(window).Data.BackupPath!, queries));

        // 開啟時會補上到本月為止的會計期間，除此之外不可有任何差異
        var after = Dump(database, queries);
        Assert.Empty(before.Except(after));
        Assert.All(after.Except(before), row => Assert.Matches(@"FROM accounting_period .*\|2026-03\|open\|", row));
        return window;
    }

    /// <summary>升級前每個資料表的查詢，明確列出欄位，之後新增的欄位才不會影響比對。</summary>
    private static List<string> Queries(string path)
    {
        using var connection = Open(path);
        return
        [
            .. Read(connection, """
                SELECT 'SELECT ' || (SELECT group_concat(name) FROM pragma_table_info(sqlite_schema.name)) || ' FROM ' || name || ' ORDER BY 1'
                FROM sqlite_schema WHERE type = 'table' AND name <> 'schema_migration' AND sql LIKE '%PRIMARY KEY CHECK (length(id) = 16)%' ORDER BY name
                """),
        ];
    }

    private static List<string> Dump(string path, List<string> queries)
    {
        using var connection = Open(path);
        return [.. queries.SelectMany(query => Read(connection, query).Select(row => $"{query}：{row}"))];
    }

    private static SqliteConnection Open(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static List<string> Read(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
        {
            rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount)
                .Select(i => reader.GetValue(i) is byte[] bytes ? Convert.ToHexString(bytes) : $"{reader.GetValue(i)}")));
        }

        return rows;
    }
}
