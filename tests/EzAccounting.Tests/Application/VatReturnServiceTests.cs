using System.Diagnostics;
using EzAccounting.Application;
using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tax;
using EzAccounting.Tests.Data;
using EzAccounting.Tests.Tax;

namespace EzAccounting.Tests.Application;

/// <summary>營業稅申報的完整流程。今天固定為 2026-11-05，公司和官方測試檔相同。</summary>
public sealed class VatReturnServiceTests : IDisposable
{
    private const string Period = "2026-10";

    private readonly TestDirectory _directory = new();
    private readonly TestClock _clock = new("2026-11-05 09:00");
    private Workspace _workspace;

    public VatReturnServiceTests()
    {
        _workspace = Open(_directory.Path, Company);
    }

    private Workspace Open(string directory, CompanyInput company)
    {
        var workspace = new Workspace(new DatabaseInitializer(directory).Initialize().DatabasePath, _clock);
        workspace.Company.SetUp(company, 0);
        return workspace;
    }

    private static CompanyInput Company => new()
    {
        Name = "測試有限公司", OpenedOn = new DateOnly(2026, 9, 1), BusinessTaxId = Documents.Company, TaxRegistrationNumber = "420127777",
        Representative = "負責人", County = "H", FilerName = "測試", PhoneArea = "02", Phone = "1234-5678",
    };

    private VatReturnService Service => _workspace.VatReturns;

    private string Output => _directory.File("輸出");

    public void Dispose() => _directory.Dispose();

    // 產生檔案

    /// <summary>規格 SC-001：從匯入到輸出的完整路徑，和已通過官方審核的檔案逐位元組相同。</summary>
    [Theory]
    [InlineData("case1_ok", 0)]
    [InlineData("case3_carry", 1_000)]
    [InlineData("case4_zero", 0)]
    [InlineData("case5_foreign", 0)]
    [InlineData("case8_formats", 0)]
    [InlineData("case9_refund", 0)]
    [InlineData("case10_receipt", 0)]
    [InlineData("case11_ranges", 0)]
    [InlineData("case12_negative", 0)]
    public void 產生的檔案和官方審核通過的完全相同(string name, int carried)
    {
        ImportCase(name);
        if (name == "case5_foreign")
        {
            Add("foreign_service", "", new DateOnly(2026, 10, 1), 50_000, account: "6116");
        }
        else if (name == "case10_receipt")
        {
            Add("receipt", "R001", new DateOnly(2026, 10, 6), 1_234);
        }

        for (var i = 0; i < 2; i++)
        {
            var folder = Service.Generate(Period, carried, Output);

            Assert.Equal(Path.Combine(Output, "11510"), folder);
            Assert.Equal([$"{Documents.Company}.TET_U", $"{Documents.Company}.TXT"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
            Assert.Equal(ReturnFileTests.Read(name, ".TXT"), Read(".TXT"));
            Assert.Equal(ReturnFileTests.Read(name, ".TET_U"), Read(".TET_U"));
        }

        Assert.Single(Ledger.Returns.List());
        Assert.Equal(carried, Service.Get(Period).CarriedForward);
        Assert.Equal("已產生申報檔，還沒標示申報", Service.Get(Period).StatusName);
    }

    /// <summary>7–8 月的憑證留到 9–10 月申報，檔案已通過官方審核。</summary>
    [Fact]
    public void 上一期晚收到的憑證和官方審核通過的完全相同()
    {
        const string Buyer = "10000004";
        _workspace = Open(_directory.File("七月開帳"), Company with { OpenedOn = new DateOnly(2026, 7, 1) });
        Add("35", "EM13000001", new DateOnly(2026, 10, 5), 100_000, counterpart: Buyer);
        Add("33", "CK13000001", new DateOnly(2026, 8, 20), 1_000, account: "4114", counterpart: Buyer, period: Period);
        Add("25", "CK25000001", new DateOnly(2026, 8, 15), 20_000, period: Period);
        Add("receipt", "R001", new DateOnly(2026, 9, 15), 500);

        Service.Generate(Period, null, Output);

        Assert.Equal(ReturnFileTests.Read("case14_late", ".TXT"), Read(".TXT"));
        Assert.Equal(ReturnFileTests.Read("case14_late", ".TET_U"), Read(".TET_U"));
    }

    [Fact]
    public void 申報資料不全時說明缺少的欄位而且不產生檔案()
    {
        _workspace.Company.Update(Company with { TaxRegistrationNumber = "", County = "", FilerName = "", Representative = "", Phone = "" });

        var view = Service.Get(Period);
        var message = Rejected(() => Service.Generate(Period, null, Output));

        Assert.False(view.CanGenerate);
        Assert.Equal("請先到「公司」頁填寫申報必要的資料：稅籍編號、縣市、申報人姓名（或負責人）、電話。", Assert.Single(view.Problems));
        Assert.Contains(view.Problems[0], message);
        Assert.False(Directory.Exists(Output));
        Assert.Empty(Ledger.Returns.List());
    }

    [Fact]
    public void 沒有填申報人時使用負責人()
    {
        _workspace.Company.Update(Company with { FilerName = "" });
        Service.Generate(Period, null, Output);
        Assert.Contains("|負責人|02|12345678|", System.Text.Encoding.UTF8.GetString(Read(".TET_U")));

        _workspace.Company.Update(Company with { FilerName = "", Representative = new string('長', 13) });
        Assert.Contains("最多 12 個字", Assert.Single(Service.Get(Period).Problems));
    }

    [Theory]
    [InlineData("ZeroRated")]
    [InlineData("Exempt")]
    public void 有零稅率或免稅銷售時拒絕(string treatment)
    {
        _workspace.Documents.Save(null, new DocumentInput
        {
            Type = "35", Number = "AB00000001", IssuedOn = new DateOnly(2026, 9, 10), Amount = 1_000, Treatment = treatment,
            Customs = treatment == "ZeroRated" ? "1" : "",
        });

        Assert.Contains("還不支援零稅率或免稅銷售", Rejected(() => Service.Generate(Period, null, Output)));
        Assert.Contains("AB00000001", Assert.Single(Service.Get(Period).Problems));
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public void 期別還沒結束時只能試算()
    {
        Add("35", "AB00000001", new DateOnly(2026, 11, 3), 10_000);

        var view = Service.Get("2026-12");

        Assert.Equal(500, view.Payable);
        Assert.Contains("2026-12-31 才結束", Assert.Single(view.Problems));
        Assert.Contains("才結束", Rejected(() => Service.Generate("2026-12", null, Output)));
    }

    [Fact]
    public void 資料夾無法寫入時說明原因()
    {
        File.WriteAllText(Output, "不是資料夾");

        Assert.Contains("無法寫入申報檔", Rejected(() => Service.Generate(Period, null, Output)));
    }

    // 期別與提醒

    [Fact]
    public void 期別清單與預設期別()
    {
        Assert.Equal([("2026-12", "期別進行中"), (Period, "還沒申報")], Service.ListPeriods().Select(period => (period.Code, period.StatusName)));
        Assert.Equal(Period, Service.DefaultPeriod());
        Assert.Contains("2026-11-15", Service.Get(Period).DueText);

        Declare(Period);

        Assert.Equal([("2026-12", "期別進行中"), (Period, "已申報")], Service.ListPeriods().Select(period => (period.Code, period.StatusName)));
        Assert.Equal("2026-12", Service.DefaultPeriod());
    }

    [Fact]
    public void 需要核對的提醒()
    {
        Add("35", "AB00000001", new DateOnly(2026, 9, 10), 1_000);
        Add("35", "AB00000003", new DateOnly(2026, 9, 11), 1_000, tax: 40);
        Add("33", "AB00000001", new DateOnly(2026, 9, 12), 5_000, account: "4114");
        _workspace.Documents.Save(null, new DocumentInput { Type = "25", Number = "CD00000001", IssuedOn = new DateOnly(2026, 9, 1), CounterpartTaxId = Documents.Other, Amount = 100, Tax = 5 });

        var view = Service.Get(Period, 70);

        Assert.Equal(
            [
                "有 1 張憑證還沒過帳。可以先產生申報檔，但標示已申報之前必須全部過帳。",
                "銷項發票缺號：AB00000002。作廢或空白未使用的發票也要登錄。",
                "稅額和銷售額的 5% 不同，請核對憑證：AB00000003。",
                "帳上的留抵稅額是 0 元，和上期留抵 70 元不同。請確認金額，或新增傳票調整。",
            ],
            view.Warnings);
        Assert.True(view.CanGenerate);
        Service.Generate(Period, 70, Output);
    }

    /// <summary>一般的合計為負數已通過官方審核（案例 12），固定資產的欄位還沒有。</summary>
    [Fact]
    public void 只有固定資產的合計為負數時提醒還沒實測()
    {
        ImportCase("case12_negative");
        Assert.Empty(Service.Get(Period).Warnings);

        Add("23", "AB10000001", new DateOnly(2026, 9, 10), 60_000, account: "1431", asset: true);
        Assert.Contains("固定資產的折讓大於進項", Assert.Single(Service.Get(Period).Warnings));
    }

    [Fact]
    public void 產生前列出官方軟體會標示的憑證號碼()
    {
        Add("22", "TRAIN001", new DateOnly(2026, 9, 10), 1_490, tax: 0);
        Add("22", "0510000001", new DateOnly(2026, 9, 10), 1_490, tax: 0);
        Add("24", "AB1", new DateOnly(2026, 9, 10), 100);

        var view = Service.Get(Period);

        Assert.True(view.CanGenerate);
        Assert.Contains("TRAIN001、AB1。", Assert.Single(view.Warnings));
    }

    // 欄位來源

    /// <summary>規格 SC-002。</summary>
    [Theory]
    [InlineData("case1_ok")]
    [InlineData("case5_foreign")]
    [InlineData("case8_formats")]
    [InlineData("case12_negative")]
    public void 每一欄都能列出來源憑證而且合計相同(string name)
    {
        ImportCase(name);

        var rows = Service.Get(Period).Sections.SelectMany(section => section.Rows).ToList();

        Assert.All(rows.Where(row => (row.Amount ?? 0) != 0 || (row.Tax ?? 0) != 0), row =>
        {
            if (!row.HasSources)
            {
                Assert.Contains(row.TaxBox, new int?[] { 108, 111, 112, 114, 115 });
                return;
            }

            var sources = Service.Sources(Period, row);
            Assert.NotEmpty(sources);
            var tolerance = sources.Count(source => source.IsInclusive);
            var sign = row.Name.StartsWith("減", StringComparison.Ordinal) ? -1 : 1;
            Assert.InRange(sources.Sum(source => source.Amount) - (sign * (row.Amount ?? 0)), -tolerance, tolerance);
            Assert.InRange(sources.Sum(source => source.Tax ?? 0) - (sign * (row.Tax ?? 0)), -tolerance, tolerance);
        });
    }

    // 標示已申報

    [Fact]
    public void 標示已申報後產生結轉傳票並清空進銷項稅額()
    {
        ImportCase("case1_ok");
        Declare(Period);

        var view = Service.Get(Period);
        Assert.Equal("已申報（2026-11-05），結轉傳票 2026-0008", view.StatusName);
        // 銷項 5,000＋12,500＋100−500，進項 1,000＋3,000
        Assert.Equal((13_100, false, false, false, true, true), (view.Payable, view.CanGenerate, view.CanMarkFiled, view.CanEditCarriedForward, view.CanCancel, view.CanExport));
        Assert.Equal((0, 0, 0, -13_100), (Balance("1268"), Balance("2204"), Balance("1269"), Balance("2194")));
        var voucher = _workspace.Vouchers.Get(_workspace.Vouchers.List().Single(item => item.Number == "2026-0008").Id);
        Assert.Equal(("營業稅結轉", new DateOnly(2026, 10, 31), "結轉 2026 年 9–10 月營業稅"), (voucher.KindName, voucher.Date, voucher.Description));
        Assert.Null(voucher.Mode);
    }

    [Fact]
    public void 還有憑證沒過帳時不能標示已申報()
    {
        _workspace.Documents.Import(_workspace.Documents.PreviewImport(MediaFileTests.CasePath("case1_ok")));
        Service.Generate(Period, null, Output);

        Assert.Contains("還有 7 張憑證沒有過帳", Rejected(() => Service.MarkFiled(Period, new DateOnly(2026, 11, 5))));
        Assert.Equal("已產生申報檔，還沒標示申報", Service.Get(Period).StatusName);
    }

    [Fact]
    public void 產生檔案後又有變動時要重新產生()
    {
        ImportCase("case1_ok");
        Assert.Contains("還沒有產生", Rejected(() => Service.MarkFiled(Period, new DateOnly(2026, 11, 5))));
        Service.Generate(Period, null, Output);
        Add("25", "ZZ00000001", new DateOnly(2026, 10, 20), 100);

        Assert.Contains("請重新產生", Rejected(() => Service.MarkFiled(Period, new DateOnly(2026, 11, 5))));

        Service.Generate(Period, null, Output);
        _workspace.Company.Update(Company with { Phone = "87654321" });
        Assert.Contains("請重新產生", Rejected(() => Service.MarkFiled(Period, new DateOnly(2026, 11, 5))));
        Declare(Period);
    }

    /// <summary>舊檔案上傳後會報錯稅額，所以畫面和再次輸出都要擋下。</summary>
    [Fact]
    public void 產生後資料有變動時舊檔案不能再輸出()
    {
        ImportCase("case1_ok");
        Service.Generate(Period, null, Output);
        AssertUsable(Service.Get(Period), true);
        Assert.Equal(Path.Combine(Output, "11510"), Service.Export(Period, Output));

        // 手動改上期留抵
        AssertUsable(Service.Get(Period, 70), false);
        AssertUsable(Service.Get(Period), true);

        // 公司資料改變，改回來後又可以使用
        _workspace.Company.Update(Company with { Phone = "87654321" });
        AssertStale();
        _workspace.Company.Update(Company with { Phone = "" });
        AssertStale();
        _workspace.Company.Update(Company);
        AssertUsable(Service.Get(Period), true);

        // 新增憑證
        Add("25", "ZZ00000001", new DateOnly(2026, 10, 20), 100);
        AssertStale();

        Service.Generate(Period, null, Output);
        AssertUsable(Service.Get(Period), true);

        void AssertStale()
        {
            AssertUsable(Service.Get(Period), false);
            var folder = _directory.File("舊檔案");
            Assert.Contains("請重新產生", Rejected(() => Service.Export(Period, folder)));
            Assert.False(Directory.Exists(folder));
        }

        static void AssertUsable(VatReturnDetail view, bool usable)
        {
            Assert.Equal((usable, usable), (view.CanMarkFiled, view.CanExport));
            Assert.Equal(usable, view.StatusName == "已產生申報檔，還沒標示申報");
            Assert.Equal(!usable, view.StatusName.Contains("請重新產生", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void 更早的期別有憑證還沒申報時提醒()
    {
        Add("35", "AB00000001", new DateOnly(2026, 9, 10), 10_000);
        _clock.Now = _clock.Now.AddMonths(2);

        Assert.Empty(Service.Get(Period).Warnings);
        Assert.Contains("從 2026 年 9–10 月起有憑證還沒標示申報", Assert.Single(Service.Get("2026-12").Warnings));

        Declare(Period);
        Assert.Empty(Service.Get("2026-12").Warnings);
    }

    [Theory]
    [InlineData("2026-10-31")]
    [InlineData("2026-11-06")]
    public void 申報日期必須在期別結束後到今天之間(string date)
    {
        Service.Generate(Period, null, Output);

        Assert.Contains("申報日期", Rejected(() => Service.MarkFiled(Period, DateOnly.Parse(date))));
    }

    [Fact]
    public void 已申報的期別不受之後的變動影響()
    {
        ImportCase("case1_ok");
        Declare(Period);
        _workspace.Company.Update(Company with { BusinessTaxId = Documents.Other, FilerName = "別人", Phone = "1" });
        Add("receipt", "", new DateOnly(2026, 10, 9), 300, account: "6115");

        var folder = Service.Export(Period, _directory.File("再次輸出"));

        Assert.Equal(ReturnFileTests.Read("case1_ok", ".TXT"), File.ReadAllBytes(Path.Combine(folder, Documents.Company + ".TXT")));
        Assert.Equal(ReturnFileTests.Read("case1_ok", ".TET_U"), File.ReadAllBytes(Path.Combine(folder, Documents.Company + ".TET_U")));
        var row = Service.Get(Period).Sections.SelectMany(section => section.Rows).Single(row => row.AmountBox == 48);
        Assert.Equal(row.Amount, Service.Sources(Period, row).Sum(source => source.Amount));
        Assert.Contains("已經標示為申報完成", Rejected(() => Service.Generate(Period, null, Output)));
    }

    [Fact]
    public void 已申報期別的憑證不能變動()
    {
        ImportCase("case1_ok");
        var draft = _workspace.Documents.Save(null, new DocumentInput
        {
            Type = "35", Number = "EJ10000099", IssuedOn = new DateOnly(2026, 11, 1), Amount = 100, CounterpartTaxId = Documents.Other, Tax = 5,
        }).Id;
        Declare(Period);
        var item = _workspace.Documents.List(Period).First(document => document.Number == "EJ10000001" && document.DirectionName == "銷項");
        var before = Dump();

        Assert.Contains("申報完成", Rejected(() => _workspace.Documents.Reopen(item.Id)));
        Assert.Contains("申報完成", Rejected(() => _workspace.Vouchers.Reverse(VoucherOf(item.Id), new DateOnly(2026, 11, 5))));
        Assert.Contains("申報完成", Rejected(() => _workspace.Vouchers.Reverse(_workspace.Vouchers.List().Single(voucher => voucher.KindName == "營業稅結轉").Id, new DateOnly(2026, 11, 5))));
        Assert.Contains("申報完成", Rejected(() => Add("35", "EJ10000050", new DateOnly(2026, 10, 9), 100)));
        Assert.Contains("申報完成", Rejected(() => _workspace.Documents.Save(draft, _workspace.Documents.Get(draft).Input with { IssuedOn = new DateOnly(2026, 10, 1), FilingPeriod = "" })));
        Assert.ThrowsAny<UserErrorException>(() => _workspace.Documents.Remove(item.Id));
        Assert.Equal(before, Dump());

        var detail = _workspace.Documents.Get(item.Id);
        Assert.Equal((true, "已申報"), (detail.IsFiled, detail.StatusName));
        _workspace.Documents.Save(item.Id, detail.Input with { Description = "補充說明" });
        Assert.Equal("補充說明", _workspace.Documents.Get(item.Id).Input.Description);
    }

    [Fact]
    public void 申報後收到的進項改到下一期()
    {
        Declare(Period);

        Assert.Equal(["2026-12"], _workspace.Documents.FilingPeriodChoices("25", "2026-10").Select(choice => choice.Code));
        var late = Add("25", "ZZ00000001", new DateOnly(2026, 10, 20), 100);
        Assert.Equal("2026-12", _workspace.Documents.Get(late).Input.FilingPeriod);
        var allowance = Add("33", "AB00000001", new DateOnly(2026, 10, 20), 100, account: "4114");
        Assert.Equal("2026-12", _workspace.Documents.Get(allowance).Input.FilingPeriod);

        var preview = _workspace.Documents.PreviewImport(MediaFileTests.CasePath("case1_ok"));

        // 4 張銷項發票只能在當期申報；3 張進項與 1 張銷貨折讓改到下一期
        Assert.Equal((4, 4), (preview.NewCount, preview.CountOf(ImportStatus.Problem)));
        Assert.All(preview.Rows.Where(row => row.Status == ImportStatus.Problem), row => Assert.Contains("已經申報，而這種憑證只能在當期申報", row.Message));
        Assert.All(preview.Rows.Where(row => row.Status == ImportStatus.New), row => Assert.Contains("改在 2026 年 11–12 月申報", row.Message));
        _workspace.Documents.Import(preview);
        Assert.Equal(6, _workspace.Documents.List("2026-12").Count);
        Assert.Empty(_workspace.Documents.List(Period));
    }

    [Fact]
    public void 留抵自動帶入下一期()
    {
        ImportCase("case3_carry");
        Declare(Period, carried: 1_000);
        Assert.Equal(2_000, Service.Get(Period).CarryForward);

        _clock.Now = _clock.Now.AddMonths(2);
        Add("35", "AB00000001", new DateOnly(2026, 11, 3), 10_000);
        var view = Service.Get("2026-12", carriedForward: 99_999);

        Assert.Equal((2_000, false), (view.CarriedForward, view.CanEditCarriedForward));
        Declare("2026-12");
        Assert.Equal(1_500, Service.Get("2026-12").CarryForward);
    }

    [Fact]
    public void 必須依期別順序申報()
    {
        _clock.Now = _clock.Now.AddMonths(4);
        Declare("2026-12");

        Assert.Contains("不能再申報更早的期別", Assert.Single(Service.Get(Period).Problems));
        _clock.Now = _clock.Now.AddMonths(2);
        Assert.Contains("請先申報 2027 年 1–2 月", Rejected(() => Service.Generate("2027-04", null, Output)));
    }

    // 退稅

    [Fact]
    public void 有固定資產而溢付時計算退稅並列出清單()
    {
        Add("25", "AB10000001", new DateOnly(2026, 9, 10), 60_000, account: "1431", asset: true, description: "筆記型電腦");
        Add("25", "AB10000002", new DateOnly(2026, 9, 20), 2_000);

        var view = Service.Get(Period);
        Assert.Equal((0, 3_000, 100), (view.Payable, view.Refund, view.CarryForward));
        Assert.Equal(new RefundItem("2026-09-10", "AB10000001", "筆記型電腦", 60_000, 3_000), Assert.Single(view.RefundItems));

        Declare(Period);
        Assert.Equal((3_000, 100, 0), (Balance("1216"), Balance("1269"), Balance("1268")));
        Assert.Equal("應收營業稅退稅款", _workspace.Accounts.List().Single(account => account.Code == "1216").Name);
        Assert.Single(Service.Get(Period).RefundItems);

        // 第二次退稅使用同一個科目
        _clock.Now = _clock.Now.AddMonths(2);
        Add("25", "AB10000003", new DateOnly(2026, 11, 20), 20_000, account: "1431", asset: true);
        Declare("2026-12");
        Assert.Equal((4_000, 100), (Balance("1216"), Balance("1269")));
    }

    /// <summary>官方規定清單上的每一筆都要在當期進銷項檔裡，收據不在其中。</summary>
    [Fact]
    public void 退稅清單只列進銷項檔裡有的憑證()
    {
        Add("25", "AB10000001", new DateOnly(2026, 9, 10), 60_000, account: "1431", asset: true);
        Add("receipt", "R001", new DateOnly(2026, 9, 11), 8_000, account: "1431", asset: true);
        // 含稅的格式 22 要列出拆算後的金額與稅額
        Add("22", "AB10000002", new DateOnly(2026, 9, 12), 2_100, account: "1431", asset: true);

        Assert.Equal(
            [("AB10000001", 60_000, 3_000), ("AB10000002", 2_000, 100)],
            Service.Get(Period).RefundItems.Select(item => (item.Number, item.Amount, item.Tax)));
    }

    [Fact]
    public void 退稅科目的編號已被使用時改用下一個()
    {
        _workspace.Accounts.Add("1216", "自訂科目", "Asset");
        Add("25", "AB10000001", new DateOnly(2026, 9, 10), 60_000, account: "1431", asset: true);

        Declare(Period);

        Assert.Equal((0, 3_000), (Balance("1216"), Balance("1217")));
    }

    // 取消與關帳

    [Fact]
    public void 取消後可以更正並重新申報()
    {
        ImportCase("case5_foreign");
        Declare(Period);
        Assert.Equal((-5_014, 0), (Balance("2194"), Balance("2204")));

        Service.Cancel(Period);

        Assert.Equal((0, -5_015), (Balance("2194"), Balance("2204")));
        Assert.Equal("申報紀錄已取消，還沒重新申報", Service.Get(Period).StatusName);
        var item = _workspace.Documents.List(Period).First(document => document.Number == "EJ10000010");
        _workspace.Documents.Reopen(item.Id);
        _workspace.Documents.Remove(item.Id);
        Declare(Period);
        Assert.Equal((-5_010, 0), (Balance("2194"), Balance("2204")));
        Assert.Equal([VatReturnStatus.Cancelled, VatReturnStatus.Filed], Ledger.Returns.List().Select(stored => stored.Status));
    }

    [Fact]
    public void 該月已關帳時結轉傳票記在最早的開放日期()
    {
        Add("35", "AB00000001", new DateOnly(2026, 9, 10), 10_000);
        _workspace.Periods.Close("2026-09");
        _workspace.Periods.Close(Period);

        Declare(Period);
        var voucher = _workspace.Vouchers.List().First();
        Assert.Equal(("營業稅結轉", new DateOnly(2026, 11, 1)), (voucher.KindName, voucher.Date));

        Service.Cancel(Period);
        Assert.Equal(0, Balance("2194"));
    }

    [Fact]
    public void 整期沒有稅額時沒有結轉傳票()
    {
        Declare(Period);

        Assert.Equal("已申報（2026-11-05），沒有稅額需要結轉", Service.Get(Period).StatusName);
        Assert.Empty(_workspace.Vouchers.List());
        Service.Cancel(Period);
        Assert.Empty(_workspace.Vouchers.List());
    }

    /// <summary>規格 SC-005。</summary>
    [Fact]
    public void 三百張憑證時一秒內完成計算()
    {
        var rows = Enumerable.Range(1, 300).Select(i => Documents.Of(DocumentType.SalesElectronic, 1_000 + i, number: $"AB{i:00000000}"));
        var path = _directory.File("many.TXT");
        File.WriteAllBytes(path, MediaFile.Write(rows, Documents.Company, "420127777"));
        _workspace.Documents.Import(_workspace.Documents.PreviewImport(path));

        var watch = Stopwatch.StartNew();
        var view = Service.Get(Period);

        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(1));
        Assert.Equal(300_000 + (300 * 301 / 2), view.Sections[0].Rows[^1].Amount);
    }

    private Ledger Ledger => new(Path.Combine(_directory.Path, "ezaccounting.db"), _clock);

    /// <summary>匯入並全部分類、過帳。</summary>
    private void ImportCase(string name)
    {
        if (new FileInfo(MediaFileTests.CasePath(name)).Length == 0)
        {
            return;
        }

        _workspace.Documents.Import(_workspace.Documents.PreviewImport(MediaFileTests.CasePath(name)));
        foreach (var item in _workspace.Documents.List().Where(item => item.StatusName == "待分類"))
        {
            var input = _workspace.Documents.Get(item.Id).Input;
            var isSale = item.DirectionName.StartsWith("銷項", StringComparison.Ordinal);
            _workspace.Documents.Save(item.Id, input with { AccountId = AccountId(isSale ? "4121" : "6113"), SettlementAccountId = AccountId("1113") });
        }

        PostAll();
    }

    private string Add(
        string type, string number, DateOnly date, decimal amount, decimal? tax = null, string? account = null, bool asset = false, string description = "",
        string counterpart = Documents.Other, string period = "")
    {
        var input = new DocumentInput
        {
            Type = type, Number = number, IssuedOn = date, Amount = amount, IsFixedAsset = asset, Description = description, FilingPeriod = period,
            CounterpartTaxId = type is "receipt" or "foreign_service" ? "" : counterpart,
            AccountId = AccountId(account ?? (type[0] == '3' ? "4121" : "6113")), SettlementAccountId = AccountId("1113"),
        };
        var id = _workspace.Documents.Save(null, input with { Tax = tax ?? _workspace.Documents.SuggestTax(input) }).Id;
        PostAll();
        return id;
    }

    private void PostAll() => _workspace.Documents.PostDrafts(_workspace.Documents.List().Where(item => item.StatusName == "草稿").Select(item => item.Id));

    /// <summary>產生檔案並標示為今天申報。</summary>
    private void Declare(string period, decimal? carried = null)
    {
        Service.Generate(period, carried, Output);
        Service.MarkFiled(period, Service.Today);
    }

    private string AccountId(string code) => _workspace.Accounts.List().Single(account => account.Code == code).Id;

    /// <summary>已過帳的借方減貸方。</summary>
    private decimal Balance(string code) => _workspace.Vouchers.List().Where(voucher => voucher.IsPosted)
        .SelectMany(voucher => _workspace.Vouchers.Get(voucher.Id).Lines).Where(line => line.AccountId == AccountId(code)).Sum(line => line.Debit - line.Credit);

    private string VoucherOf(string documentId) => _workspace.Vouchers.List()
        .First(voucher => _workspace.Vouchers.Get(voucher.Id).DocumentId == documentId).Id;

    private byte[] Read(string extension) => File.ReadAllBytes(Path.Combine(Output, "11510", Documents.Company + extension));

    private string Dump() => string.Join('\n', _workspace.Vouchers.List().Select(voucher => voucher.ToString()).Concat(_workspace.Documents.List().Select(document => document.ToString())));

    private static string Rejected(Action action) => Assert.Throws<UserErrorException>(action).Message;
}
