using System.Diagnostics;
using System.Text;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Tests.Data;
using EzAccounting.Tests.Tax;

namespace EzAccounting.Tests.Application;

/// <summary>憑證頁使用的服務。今天固定為 2026-11-05，公司和官方測試檔相同。</summary>
public sealed class DocumentServiceTests : IDisposable
{
    private const string Seller = Documents.Other;

    private readonly TestDirectory _directory = new();
    private readonly TestClock _clock = new("2026-11-05 09:00");
    private readonly Workspace _workspace;

    public DocumentServiceTests()
    {
        _workspace = new Workspace(new DatabaseInitializer(_directory.Path).Initialize().DatabasePath, _clock);
        _workspace.Company.SetUp(
            new CompanyInput
            {
                Name = "測試有限公司", OpenedOn = new DateOnly(2026, 9, 1), BusinessTaxId = Documents.Company, TaxRegistrationNumber = "420127777",
            },
            0);
    }

    private DocumentService Service => _workspace.Documents;

    public void Dispose() => _directory.Dispose();

    // 匯入

    [Theory]
    [MemberData(nameof(MediaFileTests.Cases), MemberType = typeof(MediaFileTests))]
    public void 匯入官方測試檔兩次不會重複(string name)
    {
        var path = MediaFileTests.CasePath(name);
        if (new FileInfo(path).Length == 0)
        {
            Assert.Contains("沒有任何資料", Assert.Throws<UserErrorException>(() => Service.PreviewImport(path)).Message);
            return;
        }

        var preview = Service.PreviewImport(path);
        Assert.Equal(preview.Rows.Count, preview.NewCount);
        Assert.Empty(Service.List());

        Service.Import(preview);

        Assert.Equal(preview.NewCount, Service.List().Count);
        var before = Snapshot();
        var again = Service.PreviewImport(path);
        Assert.Equal((0, preview.NewCount), (again.NewCount, again.CountOf(ImportStatus.Existing)));
        Assert.Equal(preview.Totals, again.Totals);
        Service.Import(again);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void 預覽合計和原始檔相同()
    {
        var totals = Service.PreviewImport(MediaFileTests.CasePath("case1_ok")).Totals;

        Assert.Equal(
            [
                new ImportTotal("銷項", 4, 352_100, 17_500),
                new ImportTotal("銷項折讓", 1, 10_000, 500),
                new ImportTotal("進項", 3, 83_000, 4_150),
            ],
            totals);
    }

    [Fact]
    public void 使用者補充資料並過帳後再匯入仍視為已存在()
    {
        var path = MediaFileTests.CasePath("case1_ok");
        Service.Import(Service.PreviewImport(path));
        var item = Service.List().Single(item => item.Number == "EM40000001");
        Service.Save(item.Id, Classify(Service.Get(item.Id).Input) with
        {
            CounterpartName = "餐廳", NonDeductible = "Entertainment", FilingPeriod = "2026-12", IssuedOn = new DateOnly(2026, 10, 8), Description = "客戶餐敘",
        });
        Service.PostDrafts([item.Id]);
        var before = Snapshot();

        var again = Service.PreviewImport(path);
        Service.Import(again);

        Assert.Equal(0, again.NewCount);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void 有問題的資料列列出行號與原因而其他列仍可匯入()
    {
        var preview = Preview(
            MediaFileTests.Sale,
            With(MediaFileTests.Sale, 32, "10000004"),
            With(MediaFileTests.Sale, 3, "999999999"),
            With(MediaFileTests.Sale, 24, "12345678") is var badBuyer ? With(badBuyer, 42, "10000009") : "",
            MediaFileTests.Sale[..70],
            MediaFileTests.Sale);

        Assert.Equal(1, preview.NewCount);
        Assert.Equal([2, 3, 4, 5, 6, 1], preview.Rows.Select(row => row.LineNumber));
        Assert.Contains("屬於統一編號 10000004", preview.Rows[0].Message);
        Assert.Contains("稅籍編號 999999999", preview.Rows[1].Message);
        Assert.Contains("統一編號 12345678 不正確", preview.Rows[2].Message);
        Assert.Contains("實際是 70", preview.Rows[3].Message);
        Assert.Contains("第 1 列", preview.Rows[4].Message);

        Service.Import(preview);
        Assert.Single(Service.List());
    }

    [Fact]
    public void 號碼相同但內容不同時不覆蓋原資料()
    {
        Service.Import(Preview(MediaFileTests.Sale));
        var before = Snapshot();

        var changed = Preview(With(MediaFileTests.Sale, 63, "0000005001"));
        Assert.Contains("內容不同", Assert.Single(changed.Rows).Message);
        var voided = Preview(With(With(With(MediaFileTests.Sale, 24, "        "), 50, "000000000000"), 62, "F0000000000"));
        Assert.Contains("已經作廢", Assert.Single(voided.Rows).Message);

        Assert.Equal((0, 0), (changed.NewCount, voided.NewCount));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void 內容相同的折讓單依張數比對()
    {
        var allowance = With(With(With(MediaFileTests.Sale, 1, "33"), 50, "000000001000"), 63, "0000000050");
        Service.Import(Preview(allowance));

        var preview = Preview(allowance, allowance);

        Assert.Equal((1, 1), (preview.NewCount, preview.CountOf(ImportStatus.Existing)));
        Service.Import(preview);
        Assert.Equal(2, Service.List().Count);
        Assert.Equal(0, Preview(allowance, allowance).NewCount);
    }

    [Fact]
    public void 手動輸入過的憑證匯入時視為已存在()
    {
        Service.Save(null, Purchase with { Number = "EJ10000001", Type = "35", CounterpartTaxId = "10000004", Amount = 100_000, Tax = 5_000, IssuedOn = new DateOnly(2026, 9, 3) });

        Assert.Equal(ImportStatus.Existing, Assert.Single(Preview(MediaFileTests.Sale).Rows).Status);
    }

    [Fact]
    public void 移除過的憑證不會默默加回來()
    {
        Service.Import(Preview(MediaFileTests.Sale));
        Service.Remove(Service.List()[0].Id);

        var preview = Preview(MediaFileTests.Sale);

        Assert.Equal(0, preview.NewCount);
        Assert.Contains("曾經移除", Assert.Single(preview.Rows).Message);
    }

    [Fact]
    public void 不能匯入時說明原因()
    {
        Assert.Contains("不是媒體申報檔", Assert.Throws<UserErrorException>(() => Preview("a,b,c")).Message);
        Assert.Contains("無法讀取", Assert.Throws<UserErrorException>(() => Service.PreviewImport(_directory.File("沒有.txt"))).Message);

        _workspace.Company.Update(_workspace.Company.Find()! with { BusinessTaxId = "" });
        Assert.Contains("「公司」頁", Assert.Throws<UserErrorException>(() => Preview(MediaFileTests.Sale)).Message);
    }

    /// <summary>規格 SC-003。</summary>
    [Fact]
    public void 一百列的檔案一秒內完成預覽()
    {
        var rows = Enumerable.Range(0, 100).Select(i => With(MediaFileTests.Sale, 42, $"{20000000 + i}")).ToArray();
        Preview(MediaFileTests.Sale);

        var watch = Stopwatch.StartNew();
        Assert.Equal(100, Preview(rows).NewCount);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"{watch.Elapsed}");
    }

    // 分類與傳票

    [Fact]
    public void 分類後產生拆出營業稅的傳票草稿()
    {
        var (id, warnings) = Service.Save(null, Classify(Purchase));

        Assert.Empty(warnings);
        var item = Assert.Single(Service.List("2026-10"));
        Assert.Equal((id, "草稿", 1_050m, 50m), (item.Id, item.StatusName, item.Total, item.Tax));
        var voucher = _workspace.Vouchers.Get(Assert.Single(_workspace.Vouchers.List()).Id);
        Assert.Equal((id, "憑證", new DateOnly(2026, 9, 15)), (voucher.DocumentId, voucher.KindName, voucher.Date));
        Assert.Null(voucher.Mode);
        Assert.Equal(
            [("6113 文具用品", 1_000m, 0m), ("1268 進項稅額", 50m, 0m), ("1113 銀行存款", 0m, 1_050m)],
            voucher.Lines.Select(line => (line.AccountName, line.Debit, line.Credit)));
        Assert.Contains("憑證頁", Assert.Throws<UserErrorException>(() => _workspace.Vouchers.DeleteDraft(voucher.Id)).Message);
    }

    [Fact]
    public void 同一對象再次匯入時自動分類()
    {
        var first = "254201277770000006115091234567510000200EK20000001000000020000100000010001        ";
        Service.Import(Preview(first));
        var item = Assert.Single(Service.List());
        Assert.Equal("待分類", item.StatusName);
        Assert.Empty(_workspace.Vouchers.List());
        Service.Save(item.Id, Classify(Service.Get(item.Id).Input) with { CounterpartName = "文具行", NonDeductible = "Entertainment" });

        var preview = Preview(With(first, 42, "20000002"));
        Assert.Equal(0, preview.UnclassifiedCount);
        Service.Import(preview);

        var added = Service.List().Single(row => row.Number == "EK20000002");
        Assert.Equal(("草稿", "文具行", "不可扣抵：交際應酬"), (added.StatusName, added.Counterpart, added.Note));
        Assert.Equal(new DateOnly(2026, 9, 30), _workspace.Vouchers.List().Max(voucher => voucher.Date));
    }

    [Fact]
    public void 分類一張後可以套用到同一對象的其他憑證()
    {
        string[] numbers = ["AB00000001", "AB00000002", "AB00000003"];
        var ids = numbers.Select(number => Service.Save(null, Purchase with { Number = number }).Id).ToList();
        var other = Service.Save(null, Purchase with { Number = "AB00000004", CounterpartTaxId = "10000004" }).Id;
        Assert.Equal(0, Service.ClassifyAll());

        Service.Save(ids[1], Classify(Purchase with { Number = numbers[1] }));
        Assert.Equal(2, Service.ClassifyAll());

        Assert.All(ids, id => Assert.Equal("草稿", Service.Get(id).StatusName));
        Assert.Equal("待分類", Service.Get(other).StatusName);
        Assert.Equal(3, Service.PostDrafts([.. ids, other]));
    }

    [Fact]
    public void 科目停用後不再自動帶入()
    {
        Service.Save(null, Classify(Purchase));
        _workspace.Accounts.SetActive(Account("6113"), false);

        Assert.Equal("", Service.SuggestClassification(Purchase with { Number = "AB00000002" }).AccountId);
    }

    [Fact]
    public void 沒有名稱的個人客戶視為同一類但進項不會()
    {
        var sale = new DocumentInput { Type = "35", Number = "AB00000001", IssuedOn = new DateOnly(2026, 9, 1), Amount = 2_100, AccountId = Account("4121"), SettlementAccountId = Account("1113") };
        Service.Save(null, sale);
        var ticket = new DocumentInput { Type = "22", Number = "A1", IssuedOn = new DateOnly(2026, 9, 1), Amount = 105, AccountId = Account("6114"), SettlementAccountId = Account("1111") };
        Service.Save(null, ticket);

        Assert.Equal(sale.AccountId, Service.SuggestClassification(sale with { Number = "AB00000002", AccountId = "", SettlementAccountId = "" }).AccountId);
        Assert.Equal("", Service.SuggestClassification(ticket with { Number = "A2", AccountId = "", SettlementAccountId = "" }).AccountId);
    }

    [Fact]
    public void 已關帳或早於帳務開始日的憑證記在最早的開放日期()
    {
        var early = Service.Save(null, Classify(Purchase) with { IssuedOn = new DateOnly(2026, 8, 20) }).Id;
        Assert.Equal(new DateOnly(2026, 9, 1), Assert.Single(_workspace.Vouchers.List()).Date);
        Assert.Equal("2026-08", Service.Get(early).Input.FilingPeriod);
        Service.PostDrafts([early]);
        _workspace.Periods.Close("2026-09");

        Service.Save(null, Classify(Purchase) with { Number = "AB00000002", IssuedOn = new DateOnly(2026, 9, 20) });

        var voucher = _workspace.Vouchers.List()[0];
        Assert.Equal(new DateOnly(2026, 10, 1), voucher.Date);
        Assert.Contains("憑證月份 2026-09", voucher.Description);
    }

    [Fact]
    public void 本月匯入的憑證傳票日期不會晚於今天()
    {
        Service.Save(null, Classify(Purchase) with { IssuedOn = null, Month = "2026-11" });

        Assert.Equal(new DateOnly(2026, 11, 5), Assert.Single(_workspace.Vouchers.List()).Date);
    }

    [Fact]
    public void 沖銷後更正()
    {
        var id = Service.Save(null, Classify(Purchase)).Id;
        Service.PostDrafts([id]);
        Assert.Contains("沖銷後更正", Assert.Throws<UserErrorException>(() => Service.Save(id, Classify(Purchase) with { Amount = 2_000, Tax = 100 })).Message);
        Assert.Contains("沖銷後更正", Assert.Throws<UserErrorException>(() => Service.Remove(id)).Message);

        // 申報期別與說明不影響分錄，過帳後仍可修改
        Service.Save(id, Classify(Purchase) with { FilingPeriod = "2026-12", Description = "補充" });
        Assert.Equal(("已過帳", "2026-12"), (Service.Get(id).StatusName, Service.Get(id).Input.FilingPeriod));

        Service.Reopen(id);
        Assert.Equal("草稿", Service.Get(id).StatusName);

        // 原月份沒有關帳，沖銷和原傳票在同一天
        Assert.All(_workspace.Vouchers.List(), voucher => Assert.Equal(new DateOnly(2026, 9, 15), voucher.Date));

        Service.Save(id, Classify(Purchase) with { Amount = 2_000, Tax = 100 });
        Service.PostDrafts([id]);
        Assert.Equal(("已過帳", "2026-0003"), (Service.Get(id).StatusName, Service.Get(id).VoucherNumber));
        Assert.Throws<UserErrorException>(() => Service.Reopen(Service.Save(null, Purchase with { Number = "AB00000009" }).Id));
    }

    [Fact]
    public void 從傳票沖銷或科目停用後顯示尚未入帳()
    {
        var id = Service.Save(null, Classify(Purchase)).Id;
        Service.PostDrafts([id]);
        _workspace.Vouchers.Reverse(Assert.Single(_workspace.Vouchers.List()).Id, new DateOnly(2026, 11, 5));
        Assert.Equal("尚未入帳", Service.Get(id).StatusName);
        Assert.All(_workspace.Vouchers.List(), voucher => Assert.Equal(id, _workspace.Vouchers.Get(voucher.Id).DocumentId));

        Service.Save(id, Classify(Purchase));
        Service.PostDrafts([id]);
        _workspace.Accounts.SetActive(Account("6113"), false);
        Service.Reopen(id);
        Assert.Equal("尚未入帳", Service.Get(id).StatusName);
    }

    [Fact]
    public void 作廢發票不產生傳票而且清除金額()
    {
        var sale = Classify(new DocumentInput { Type = "35", Number = "AB00000001", IssuedOn = new DateOnly(2026, 9, 1), CounterpartTaxId = Seller, Amount = 1_000, Tax = 50 });
        var id = Service.Save(null, sale).Id;

        Service.Save(id, sale with { Treatment = "Void" });

        var detail = Service.Get(id);
        Assert.Equal(("作廢", 0m, 0m, ""), (detail.StatusName, detail.Input.Amount, detail.Input.Tax, detail.Input.CounterpartTaxId));
        Assert.Empty(_workspace.Vouchers.List());
    }

    // 輸入

    [Fact]
    public void 內容不正確時列出所有原因而且不儲存()
    {
        var error = Assert.Throws<UserErrorException>(() => Service.Save(null, Purchase with { Number = "123", CounterpartTaxId = "1", Amount = 0 }));

        Assert.Equal(3, error.Message.Split('\n').Length);
        Assert.Contains("憑證日期", Assert.Throws<UserErrorException>(() => Service.Save(null, Purchase with { IssuedOn = null })).Message);
        Assert.Contains("一起選", Assert.Throws<UserErrorException>(() => Service.Save(null, Purchase with { AccountId = Account("6113") })).Message);
        Assert.Empty(Service.List());

        Service.Save(null, Purchase);
        Assert.Contains("已經登錄過", Assert.Throws<UserErrorException>(() => Service.Save(null, Purchase)).Message);
    }

    [Fact]
    public void 自動帶入稅額並接受小寫的發票號碼()
    {
        Assert.Equal(50, Service.SuggestTax(Purchase));
        Assert.Equal(0, Service.SuggestTax(new DocumentInput { Type = "35", Amount = 1_000 }));
        Assert.True(Service.IsTaxInclusive(new DocumentInput { Type = "35" }));
        Assert.False(Service.IsTaxInclusive(Purchase));

        var id = Service.Save(null, Purchase with { Number = " ab00000001 " }).Id;
        Assert.Equal("AB00000001", Service.Get(id).Input.Number);
        Assert.Contains("5%", Assert.Single(Service.Save(null, Purchase with { Number = "AB00000002", Tax = 49 }).Warnings));
    }

    [Fact]
    public void 切換種類時清除用不到的欄位()
    {
        var id = Service.Save(null, Purchase with
        {
            Type = "foreign_service", Number = "INV-1", IsFixedAsset = true, NonDeductible = "Other", NumberEnd = "1", Customs = "1", CounterpartTaxId = "",
        }).Id;

        var input = Service.Get(id).Input;
        Assert.Equal((0m, false, "", "", ""), (input.Tax, input.IsFixedAsset, input.NonDeductible, input.NumberEnd, input.Customs));
        Assert.Equal("INV-1", input.Number);
    }

    [Theory]
    [InlineData("25", "6113")]
    [InlineData("33", "4114")]
    [InlineData("35", "4121")]
    public void 依種類列出可以選的科目(string type, string expected)
    {
        var accounts = Service.Accounts(type);

        Assert.Contains(accounts.Purposes, item => item.Code == expected);
        Assert.Equal("1113", accounts.Settlements[0].Code);
        if (type != "25")
        {
            Assert.Equal(type == "33", accounts.Purposes[0].Code == "4114");
        }
    }

    [Fact]
    public void 期別選項()
    {
        Assert.Equal(["2026-10", "2026-12"], Service.FilingPeriodChoices("25", "2026-09").Select(choice => choice.Code));
        Assert.Equal(["2026-10"], Service.FilingPeriodChoices("35", "2026-09").Select(choice => choice.Code));
        Assert.Equal(new Choice("2026-12", "2026 年 11–12 月"), Assert.Single(Service.ListPeriods()));
        Service.Save(null, Purchase);
        Assert.Equal(["2026-12", "2026-10"], Service.ListPeriods().Select(choice => choice.Code));
    }

    [Fact]
    public void 附件可以從憑證與傳票開啟()
    {
        var id = Service.Save(null, Classify(Purchase)).Id;
        var source = _directory.File("發票.pdf");
        File.WriteAllText(source, "內容");

        Service.AddAttachment(id, source);

        var attachment = Assert.Single(Service.Get(id).Attachments);
        Assert.Equal(("發票.pdf", "1 KB"), (attachment.FileName, attachment.SizeText));
        var fromVoucher = Service.Get(_workspace.Vouchers.Get(_workspace.Vouchers.List()[0].Id).DocumentId!).Attachments;
        Assert.Equal("內容", File.ReadAllText(Service.GetAttachmentPath(Assert.Single(fromVoucher).Id)));

        Service.RemoveAttachment(attachment.Id);
        Assert.Empty(Service.Get(id).Attachments);
        Assert.Contains("找不到", Assert.Throws<UserErrorException>(() => Service.AddAttachment(id, _directory.File("沒有.pdf"))).Message);
        Assert.Contains("PDF", Assert.Throws<UserErrorException>(() => Service.AddAttachment(id, MediaFileTests.CasePath("case1_ok"))).Message);
    }

    [Fact]
    public void 每一種憑證都能儲存並取回()
    {
        var sequence = 10_000_000;
        foreach (var type in DocumentService.Types)
        {
            var document = Documents.Of(EzAccounting.Core.DocumentType.FromCode(type.Code));
            var input = new DocumentInput
            {
                Type = type.Code, Number = document.Number.StartsWith("AB", StringComparison.Ordinal) ? $"AB{sequence++}" : document.Number, IssuedOn = document.IssuedOn, CounterpartTaxId = document.CounterpartTaxId ?? "",
                Amount = document.Amount, Tax = document.Tax, AccountId = Service.Accounts(type.Code).Purposes[0].Id,
                SettlementAccountId = Service.Accounts(type.Code).Settlements[0].Id,
            };
            var id = Service.Save(null, input).Id;

            Assert.Equal(input with { Month = "2026-09", FilingPeriod = "2026-10" }, Service.Get(id).Input);
            Assert.Equal("草稿", Service.Get(id).StatusName);
        }

        Assert.Equal(DocumentService.Types.Count, Service.PostDrafts(Service.List().Select(item => item.Id)));
    }

    private static DocumentInput Purchase => new()
    {
        Type = "25", Number = "AB00000001", IssuedOn = new DateOnly(2026, 9, 15), CounterpartTaxId = Seller, Amount = 1_000, Tax = 50,
    };

    private DocumentInput Classify(DocumentInput input) => input with
    {
        AccountId = Account(input.Type[0] == '3' ? "4121" : "6113"), SettlementAccountId = Account("1113"),
    };

    private string Account(string code) => _workspace.Accounts.List().Single(account => account.Code == code).Id;

    private ImportPreview Preview(params string[] rows)
    {
        var path = _directory.File("匯入.TXT");
        File.WriteAllText(path, string.Join("\r\n", rows) + "\r\n", Encoding.ASCII);
        return Service.PreviewImport(path);
    }

    private static string With(string row, int position, string text) => MediaFileTests.With(row, position, text);

    /// <summary>憑證與傳票的內容，用來確認沒有任何改變。</summary>
    private string Snapshot() => string.Join('\n', [
        .. Service.List().Select(item => $"{item} {Service.Get(item.Id).Input}"), .. _workspace.Vouchers.List().Select(voucher => voucher.ToString())]);
}
