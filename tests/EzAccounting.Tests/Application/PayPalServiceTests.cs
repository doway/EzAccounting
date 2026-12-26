using EzAccounting.Application;
using EzAccounting.Tests.Tax;
using static EzAccounting.Tests.Application.PayPalSample;

namespace EzAccounting.Tests.Application;

/// <summary>PayPal 頁使用的服務。今天固定為 2026-11-05，帳務從 2026-09-01 開始。</summary>
public sealed class PayPalServiceTests : PayPalTestBase
{
    // 匯入

    [Fact]
    public void 匯入範例檔兩次不會重複()
    {
        var preview = Service.PreviewImport(FilePath);
        Assert.Equal((6, 0, 2, 0), Counts(preview));
        Assert.Empty(Service.List());
        Assert.Contains("Transaction Event Code", Assert.Single(preview.Notes));

        Service.Import(preview);

        Assert.Equal(6, Service.List().Count);
        var again = Service.PreviewImport(FilePath);
        Assert.Equal((0, 6, 2, 0), Counts(again));
        Service.Import(again);
        Assert.Equal(6, Service.List().Count);

        static (int, int, int, int) Counts(PayPalImportPreview preview) =>
            (preview.NewCount, preview.CountOf(PayPalImportStatus.Existing), preview.CountOf(PayPalImportStatus.Skipped), preview.CountOf(PayPalImportStatus.Problem));
    }

    [Fact]
    public void 電子郵件不會保存()
    {
        Service.Import(Service.PreviewImport(FilePath));

        var content = File.ReadAllBytes(DatabasePath);
        Assert.Equal(-1, content.AsSpan().IndexOf("example.com"u8));
        Assert.NotEqual(-1, content.AsSpan().IndexOf("FAKE0001"u8));
    }

    [Fact]
    public void 同一筆交易的金額改變時不覆蓋()
    {
        Import(Row("T1", "09/20/2026", "100.00"));

        var row = Assert.Single(Preview(Row("T1", "09/20/2026", "120.00")).Rows);

        Assert.Equal(PayPalImportStatus.Problem, row.Status);
        Assert.Contains("金額不同", row.Message);
    }

    [Fact]
    public void 日期順序與時區由使用者選擇()
    {
        var path = Write(Row("T1", "09/05/2026", "1.00", ("TimeZone", "CST")));

        var preview = Service.PreviewImport(path);
        Assert.Equal((true, true, 0), (preview.NeedsChoice, preview.NeedsDateOrder, preview.NewCount));
        Assert.Equal(["CST"], preview.UnknownTimeZones);

        preview = Service.PreviewImport(path, PayPalService.DateOrders[0].Code, PayPalService.TimeZones[0].Code);
        Assert.False(preview.NeedsChoice);
        Assert.Equal("2026-09-05 09:00", Assert.Single(preview.Rows).TimeText);
        Assert.All(PayPalService.TimeZones, zone => Assert.NotNull(TimeZoneInfo.FindSystemTimeZoneById(zone.Code)));
    }

    [Fact]
    public void 還沒入帳的匯入可以整次復原()
    {
        Service.Import(Service.PreviewImport(FilePath));
        Clock.Now += TimeSpan.FromMinutes(1);
        var other = Import(Row("T1", "10/20/2026", "-5.00"));

        Assert.True(Service.Get(other).CanRemoveImport);
        Service.RemoveImport(other);
        Assert.Equal(6, Service.List().Count);

        Pay("FAKE0001", Invoice("AB12345678", 1_000, 31.5m), 31m);
        Assert.False(Service.Get(Id("FAKE0004")).CanRemoveImport);
        Assert.Throws<UserErrorException>(() => Service.RemoveImport(Id("FAKE0004")));
        Assert.Equal(6, Service.List().Count);
    }

    // 入帳

    /// <summary>規格 SC-001：處理到哪一筆，和 PayPal 的差額都是 0。</summary>
    [Fact]
    public void 處理範例檔的完整流程()
    {
        Service.Import(Service.PreviewImport(FilePath));
        AssertBalanced();
        Assert.Equal(("USD", 0m, 335.70m, -50m, 285.70m), Key(Service.Balances()[0]));

        // 開立時 31.5，收款時 31：少收 1,000 × 0.5
        var receipt = Pay("FAKE0001", Invoice("AB12345678", 1_000, 31.5m), 31m);
        Assert.Equal(
            [("1116 PayPal（USD）", 29_626.70m, 0m), ("7243 手續費支出", 1_373.30m, 0m), ("1191 應收帳款", 0m, 31_500m), ("7182 兌換損失", 500m, 0m)],
            receipt.Lines.Select(line => (line.AccountName, line.Debit, line.Credit)));
        Assert.Equal("兌換損失 500 元", receipt.Result);
        AssertBalanced();

        var conversion = Post("FAKE0003", Service.Get(Id("FAKE0003")).Suggestion with { Rate = 35m, RateSource = "某銀行 2026-09-15" });
        Assert.Equal("兌換利益 50 元", conversion.Result);
        Assert.All([Id("FAKE0002"), Id("FAKE0003")], id => Assert.True(Service.Get(id).Item.IsPosted));
        AssertBalanced();

        Post("FAKE0004", new PayPalEntry { AccountId = AccountId("6135"), Rate = 31m, RateSource = "某銀行" });
        AssertBalanced();

        var withdrawal = Service.Get(Id("FAKE0006"));
        Assert.Equal(AccountId("1113"), withdrawal.Suggestion.AccountId);
        Post("FAKE0006", withdrawal.Suggestion with { TwdAmount = 15_600 });
        AssertBalanced();

        Assert.Equal([("USD", 335.70m, 0m, -50m, 285.70m), ("EUR", 90m, 0m, 0m, 90m)], Service.Balances().Select(Key));
        Assert.Empty(Service.List(pendingOnly: true));

        // 由最近一筆開始取消，每一步都對得起來
        foreach (var code in new[] { "FAKE0006", "FAKE0004", "FAKE0003", "FAKE0001" })
        {
            Service.Undo(Id(code));
            AssertBalanced();
        }

        Assert.All(Service.Balances(), balance => Assert.Equal((0, 0), (balance.Book, balance.BookTwd)));

        static (string, decimal, decimal, decimal, decimal?) Key(PayPalBalance balance) => (balance.Currency, balance.Book, balance.Pending, balance.Held, balance.PayPal);
    }

    [Fact]
    public void 只能從最近一筆開始取消()
    {
        Service.Import(Service.PreviewImport(FilePath));
        Pay("FAKE0001", Invoice("AB12345678", 1_000, 31.5m), 31m);
        Post("FAKE0004", new PayPalEntry { AccountId = AccountId("6135"), TwdAmount = 620 });

        var message = Assert.Throws<UserErrorException>(() => Service.Undo(Id("FAKE0001"))).Message;

        Assert.Contains("最近", message);
        Assert.Contains("取消", Assert.Throws<UserErrorException>(() => Workspace.Documents.Reopen(Workspace.Documents.List().Single().Id)).Message);
    }

    [Fact]
    public void 收款一定要對應金額相同的憑證()
    {
        var id = Import(Row("T1", "09/20/2026", "100.00"));
        Assert.Contains(Service.Get(id).Notes, note => note.Contains("找不到", StringComparison.Ordinal));
        Assert.Contains("營業稅才不會漏報", Assert.Throws<UserErrorException>(() => Service.Preview(id, Rate(31))).Message);

        var other = Invoice("AB00000001", 99, 31);
        var cash = Invoice("AB00000002", 100, 31, settlement: "1113");
        var draft = Invoice("AB00000003", 100, 31, post: false);
        var twd = Invoice("AB00000004", 0, 0, amount: 3_100);
        Assert.Empty(Service.Get(id).Documents);
        Assert.All([other, cash, draft, twd], document => Assert.Throws<UserErrorException>(() => Service.Post(id, Rate(31) with { DocumentId = document })));

        var match = Invoice("AB00000005", 100, 31);
        var detail = Service.Get(id);
        Assert.Equal(match, Assert.Single(detail.Documents).Id);
        Assert.Equal((match, true), (detail.Suggestion.DocumentId, detail.NeedsRate));
        Assert.Contains("匯率來源", Assert.Throws<UserErrorException>(() => Service.Preview(id, detail.Suggestion with { Rate = 31 })).Message);
        Assert.Contains("匯率", Assert.Throws<UserErrorException>(() => Service.Preview(id, detail.Suggestion with { RateSource = "某銀行" })).Message);

        Service.Post(id, detail.Suggestion with { Rate = 31, RateSource = "某銀行" });

        Assert.Equal((true, false), (Service.Get(id).Item.IsPosted, Service.Get(id).NeedsRate));
        Assert.True(Workspace.Documents.Get(match).IsPaid);
        var second = Import(Row("T2", "09/21/2026", "100.00"));
        Assert.Empty(Service.Get(second).Documents);
    }

    [Fact]
    public void 新臺幣收款不需要匯率()
    {
        var id = Import(Row("T1", "09/20/2026", "1050.00", ("Currency", "TWD"), ("Fee", "-50.00"), ("Net", "1000.00")));
        Invoice("AB00000001", 0, 0, amount: 1_050);
        var detail = Service.Get(id);

        Assert.False(detail.NeedsRate);
        Service.Post(id, detail.Suggestion);

        Assert.Equal((1_000m, 1_000m), (Service.Balances().Single().Book, Service.Balances().Single().BookTwd));
        Post(Import(Row("T2", "09/21/2026", "-1000.00", ("Currency", "TWD"), ("Type", "General Withdrawal"))), new PayPalEntry { AccountId = AccountId("1113"), TwdAmount = 985 });
        Assert.Equal((0m, 0m), (Service.Balances().Single().Book, Service.Balances().Single().BookTwd));
    }

    [Fact]
    public void 其他收支不能記入營業收入或收入的應收帳款()
    {
        var inflow = Import(Row("T1", "09/20/2026", "100.00"));
        Service.SetKind(inflow, "Other");
        var accounts = Service.Get(inflow).Accounts.Select(account => account.Code).ToList();

        Assert.DoesNotContain("4121", accounts);
        Assert.DoesNotContain("1191", accounts);
        Assert.Contains("7181", accounts);
        Assert.Throws<UserErrorException>(() => Service.Post(inflow, Rate(31) with { AccountId = AccountId("4121") }));
        Assert.Throws<UserErrorException>(() => Service.Post(inflow, Rate(31) with { AccountId = AccountId("1191") }));
        Assert.Contains(Service.Get(inflow).Notes, note => note.Contains("漏報", StringComparison.Ordinal));

        // 退款會減少應收帳款，要先有折讓單
        var refund = Import(Row("T2", "09/21/2026", "-100.00", ("Type", "Payment Refund")));
        Assert.Equal(AccountId("1191"), Service.Get(refund).Suggestion.AccountId);
        Assert.Contains(Service.Get(refund).Notes, note => note.Contains("折讓單", StringComparison.Ordinal));
    }

    [Fact]
    public void 分類只能改成合理的選項()
    {
        var receipt = Import(Row("T1", "09/20/2026", "100.00"));
        Assert.Equal(["Receipt", "Other"], Service.Get(receipt).Kinds.Select(kind => kind.Code));
        Assert.Throws<UserErrorException>(() => Service.SetKind(receipt, "Hold"));

        var unknown = Import(Row("T2", "09/21/2026", "100.00", ("Type", "Something New")));
        Assert.Equal("待分類", Service.Get(unknown).Item.StatusName);
        Assert.Contains("分類", Assert.Throws<UserErrorException>(() => Service.Preview(unknown, Rate(31))).Message);
        Service.SetKind(unknown, "Hold");
        Assert.Equal("不入帳", Service.Get(unknown).Item.StatusName);
        Assert.Equal(100, Service.Balances().Single().Held);
        Service.SetKind(unknown, "Receipt");
        Assert.True(Service.Get(unknown).Item.IsPending);

        var hold = Import(Row("T3", "09/22/2026", "-5.00", ("Type", "Payment Hold")));
        Assert.Empty(Service.Get(hold).Kinds);
        Assert.Throws<UserErrorException>(() => Service.Post(hold, Rate(31)));
    }

    [Fact]
    public void 匯率和新臺幣金額只能填一個()
    {
        var id = Fund(100, 30);
        var pay = Import(Row("T2", "09/21/2026", "-10.00"));
        var entry = new PayPalEntry { AccountId = AccountId("6135") };

        Assert.Contains("只能填一個", Assert.Throws<UserErrorException>(() => Service.Preview(pay, entry with { Rate = 31, RateSource = "a", TwdAmount = 310 })).Message);
        Assert.Contains("不正確", Assert.Throws<UserErrorException>(() => Service.Preview(pay, entry with { TwdAmount = -1 })).Message);
        Assert.Contains("對方科目", Assert.Throws<UserErrorException>(() => Service.Preview(pay, new PayPalEntry { TwdAmount = 310 })).Message);
        Assert.Equal("兌換利益 10 元", Service.Preview(pay, entry with { TwdAmount = 310 }).Result);
        Assert.True(Service.Get(id).Item.IsPosted);
    }

    [Fact]
    public void 原幣不足與手續費過高時拒絕()
    {
        Fund(100, 30);
        var pay = Import(Row("T2", "09/21/2026", "-100.01"));
        Assert.Contains("不夠", Assert.Throws<UserErrorException>(() => Service.Post(pay, new PayPalEntry { AccountId = AccountId("6135"), TwdAmount = 3_000 })).Message);

        var tiny = Import(Row("T3", "09/22/2026", "0.30", ("Fee", "-0.30"), ("Net", "0.00")));
        Assert.Contains("手續費大於或等於總額", Assert.Throws<UserErrorException>(() => Service.Preview(tiny, Rate(31))).Message);
    }

    [Fact]
    public void 補登較早的交易時記在最後的日期並註明()
    {
        Fund(100, 30);
        var late = Import(Row("T0", "09/05/2026", "-10.00"));

        var preview = Service.Preview(late, new PayPalEntry { AccountId = AccountId("6135"), TwdAmount = 310 });

        Assert.Equal(new DateOnly(2026, 9, 20), preview.Date);
        Assert.EndsWith("（實際日期 2026-09-05）", preview.Description);
        var later = Import(Row("T9", "09/25/2026", "-1.00"));
        Assert.Contains(Service.Get(later).Notes, note => note.Contains("1 筆較早", StringComparison.Ordinal));
    }

    [Fact]
    public void 已關帳的月份改記在下一個還沒關帳的日期()
    {
        var id = Import(Row("T1", "09/20/2026", "100.00"));
        Invoice("AB12345678", 100, 31);
        Workspace.Periods.Close("2026-09");

        Assert.Equal(new DateOnly(2026, 10, 1), Service.Preview(id, Service.Get(id).Suggestion with { Rate = 31, RateSource = "某銀行" }).Date);
    }

    [Fact]
    public void 換匯配對不明時由使用者選擇()
    {
        Fund(100, 30);
        var from = Import(Conversion("C1", "-10.00", "USD"));
        Import(Conversion("C2", "9.00", "EUR"));
        Import(Conversion("C3", "8.00", "GBP"));

        var detail = Service.Get(from);
        Assert.Equal((2, ""), (detail.Pairs.Count, detail.Suggestion.PairId));
        Assert.Contains("另一列", Assert.Throws<UserErrorException>(() => Service.Preview(from, Rate(35))).Message);
        Assert.Equal("兌換利益 15 元", Service.Preview(from, Rate(35) with { PairId = detail.Pairs[0].Id }).Result);
    }

    [Fact]
    public void 換成新臺幣不需要匯率()
    {
        Fund(100, 30);
        var from = Import(Conversion("C1", "-10.00", "USD"));
        Import(Conversion("C2", "310.00", "TWD"));

        var detail = Service.Get(from);

        Assert.False(detail.NeedsRate);
        Assert.Equal("兌換利益 10 元", Service.Preview(from, detail.Suggestion).Result);
    }

    [Fact]
    public void 餘額無法判斷時不顯示差額()
    {
        Import(Row("T1", "09/20/2026", "100.00"));
        Assert.Null(Service.Balances().Single().Difference);

        // 同一時間的兩筆，依餘額的先後判斷最後一筆
        Import(Row("T2", "09/21/2026", "-10.00", ("Balance", "90.00")), Row("T3", "09/21/2026", "-20.00", ("Balance", "70.00")));
        Assert.Equal((70m, 0m), (Service.Balances().Single().PayPal, Service.Balances().Single().Difference));

        Import(Row("T4", "09/22/2026", "-10.00", ("Balance", "55.00")));
        Assert.Equal(-5, Service.Balances().Single().Difference);
    }

    // 憑證與申報

    [Fact]
    public void 由收款帶入新憑證()
    {
        var id = Import(Row("T1", "09/20/2026", "100.00", ("Invoice Number", "INV-7")));

        var input = Workspace.Documents.ConvertForeign(Service.PrefillDocument(id) with { Number = "AB12345678", ExchangeRate = 31.234m, RateSource = "某銀行" });

        // 沒有買受人統編時，銷售額填含稅總額
        Assert.Equal(("35", new DateOnly(2026, 9, 20), "Example Studio", 3_123m, 0m), (input.Type, input.IssuedOn, input.CounterpartName, input.Amount, input.Tax));
        Workspace.Documents.PostDrafts([Workspace.Documents.Save(null, input).Id]);
        Assert.Single(Service.Get(id).Documents);
        var taxed = Workspace.Documents.ConvertForeign(input with { CounterpartTaxId = Documents.Other });
        Assert.Equal((2_974m, 149m), (taxed.Amount, taxed.Tax));
    }

    [Fact]
    public void 憑證的外幣欄位可以讀回並檢查()
    {
        var id = Invoice("AB12345678", 100, 31.234m, post: false);
        var detail = Workspace.Documents.Get(id);

        Assert.Equal(("USD", 100m, 31.234m, "某銀行"), (detail.Input.Currency, detail.Input.ForeignAmount, detail.Input.ExchangeRate, detail.Input.RateSource));
        Assert.Contains(detail.Fields, field => field.Name == "外幣" && field.Value.Contains("USD 100.00", StringComparison.Ordinal));
        foreach (var wrong in new[]
                 {
                     detail.Input with { ExchangeRate = 0 }, detail.Input with { ForeignAmount = 0 }, detail.Input with { RateSource = " " },
                     detail.Input with { ForeignAmount = 0.001m }, detail.Input with { ForeignAmount = decimal.MaxValue }, detail.Input with { ExchangeRate = decimal.MaxValue },
                 })
        {
            Assert.Throws<UserErrorException>(() => Workspace.Documents.Save(id, wrong));
        }

        // 進項與折讓沒有外幣，改變種類時清除
        Workspace.Documents.Save(id, detail.Input with { Type = "33", Amount = 100, Tax = 5, CounterpartTaxId = Documents.Other });
        Assert.Equal("", Workspace.Documents.Get(id).Input.Currency);
    }

    [Fact]
    public void 有沒處理的收款時不能申報()
    {
        Import(Row("T1", "10/31/2026", "100.00", ("Time", "23:59:00")), Row("T2", "11/01/2026", "5.00", ("Time", "00:01:00")));

        var problem = Assert.Single(Workspace.VatReturns.Get("2026-10").Problems);
        Assert.Contains("有 1 筆 PayPal 收款還沒處理", problem);
        Assert.Contains("2026-10-31 Example Studio", problem);
        var folder = Folder.File("輸出");
        Assert.Contains("PayPal", Assert.Throws<UserErrorException>(() => Workspace.VatReturns.Generate("2026-10", null, folder)).Message);
        Assert.False(Directory.Exists(folder));

        Pay("T1", Invoice("AB12345678", 100, 31), 31);
        Assert.Empty(Workspace.VatReturns.Get("2026-10").Problems);
        Workspace.VatReturns.Generate("2026-10", null, folder);

        // 產生後才匯入收款，也不能標示已申報
        Import(Row("T3", "10/15/2026", "7.00", ("Type", "Something New")));
        Assert.Contains("PayPal", Assert.Throws<UserErrorException>(() => Workspace.VatReturns.MarkFiled("2026-10", new DateOnly(2026, 11, 5))).Message);
    }

    [Fact]
    public void 一般傳票與憑證不能使用PayPal科目()
    {
        Fund(100, 30);
        var paypal = AccountId("1116");

        foreach (var mode in Enum.GetValues<EntryMode>())
        {
            var choices = Workspace.Vouchers.Choices(mode);
            Assert.DoesNotContain(paypal, choices.From.Concat(choices.To).Select(account => account.Id));
        }

        var documents = Workspace.Documents.Accounts("35");
        Assert.DoesNotContain(paypal, documents.Purposes.Concat(documents.Settlements).Select(account => account.Id));
        var input = new VoucherInput(EntryMode.General, new DateOnly(2026, 9, 25), "轉帳", [new(AccountId("1113"), 1, 0), new(paypal, 0, 1)]);
        Assert.Contains("PayPal", Assert.Throws<UserErrorException>(() => Workspace.Vouchers.SaveDraft(null, input)).Message);
        Assert.Contains(Workspace.Vouchers.List(), voucher => voucher.KindName == "PayPal");
    }
}
