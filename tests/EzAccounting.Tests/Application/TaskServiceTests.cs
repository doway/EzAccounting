using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Tests.Data;
using EzAccounting.Tests.Tax;

namespace EzAccounting.Tests.Application;

/// <summary>待辦、引導與提醒。公司從 2026-09-01 開始記帳，今天是 2026-11-05。</summary>
public sealed class TaskServiceTests : IDisposable
{
    private const string Vat = "vat:2026-10";

    private readonly TestDirectory _directory = new();
    private readonly TestClock _clock = new("2026-11-05 10:00");
    private readonly string _database;
    private Workspace _workspace;

    public TaskServiceTests()
    {
        _database = new DatabaseInitializer(_directory.Path).Initialize().DatabasePath;
        _workspace = new Workspace(_database, _clock);
        _workspace.Company.SetUp(Company, 0);
    }

    private static CompanyInput Company => new()
    {
        Name = "測試有限公司", OpenedOn = new DateOnly(2026, 9, 1), BusinessTaxId = Documents.Company, TaxRegistrationNumber = "420127777",
        Representative = "負責人", County = "H", FilerName = "測試", PhoneArea = "02", Phone = "12345678",
    };

    private TaskService Service => _workspace.Tasks;

    public void Dispose() => _directory.Dispose();

    // 待辦

    [Fact]
    public void 未來一年的行事曆()
    {
        Assert.Equal(
            [
                (Vat, "營業稅 2026 年 9–10 月", "2026-11-15", "還有 10 天", TaskUrgency.DueSoon),
                ("vat:2026-12", "營業稅 2026 年 11–12 月", "2027-01-15", "期別進行中", TaskUrgency.Upcoming),
                ("withholding:2026", "扣繳憑單 2026 年度", "2027-01-31", "還有 87 天", TaskUrgency.Upcoming),
                ("vat:2027-02", "營業稅 2027 年 1–2 月", "2027-03-15", "期別進行中", TaskUrgency.Upcoming),
                ("shareholder:2026", "主要股東資訊 2026 年度", "2027-03-31", "還有 146 天", TaskUrgency.Upcoming),
                ("vat:2027-04", "營業稅 2027 年 3–4 月", "2027-05-15", "期別進行中", TaskUrgency.Upcoming),
                ("income_tax:2026", "營所稅結算 2026 年度", "2027-05-31", "還有 207 天", TaskUrgency.Upcoming),
                ("vat:2027-06", "營業稅 2027 年 5–6 月", "2027-07-15", "期別進行中", TaskUrgency.Upcoming),
                ("vat:2027-08", "營業稅 2027 年 7–8 月", "2027-09-15", "期別進行中", TaskUrgency.Upcoming),
                ("provisional_tax:2027", "營所稅暫繳 2027 年度", "2027-09-30", "還有 329 天", TaskUrgency.Upcoming),
            ],
            Service.List().Select(item => (item.Id, item.Name, item.DateText, item.StatusText, item.Urgency)));
        Assert.Contains("沒有銷售也沒有進項，仍然要申報", Service.Get(Vat).Notes[0]);
    }

    [Theory]
    [InlineData("2026-11-01 08:00", "還有 14 天", "Upcoming", null)]
    [InlineData("2026-11-15 08:00", "今天到期", "DueSoon", "請立刻處理")]
    [InlineData("2026-11-16 23:00", "今天是最後一天", "DueSoon", "請立刻處理")]
    [InlineData("2026-11-17 00:30", "已逾期 1 天", "Overdue", "營業稅法第 49、50 條")]
    public void 期限的狀態與警示(string now, string status, string urgency, string? alert)
    {
        SetNow(now);

        var detail = Service.Get(Vat);

        Assert.Equal((status, urgency), (detail.Item.StatusText, detail.Item.Urgency.ToString()));
        Assert.Equal("法定期限 2026-11-15（週日），可順延到 2026-11-16", detail.DueText);
        Assert.Equal(alert is null, detail.Alert is null);
        Assert.Contains(alert ?? "", detail.Alert ?? "");
        Assert.Equal(Vat, Service.List()[0].Id);
    }

    [Fact]
    public void 可以標示與取消標示完成()
    {
        foreach (var (id, text, status) in new[] { ("shareholder:2026", "標示完成", "已完成"), (Vat, "已用其他方式申報", "已用其他方式申報") })
        {
            Assert.Equal((text, false), (Service.Get(id).MarkText, Service.Get(id).CanUnmark));
            Service.Mark(id);

            Assert.Equal((status, TaskUrgency.Done), (Find(id).StatusText, Find(id).Urgency));
            Assert.Equal((null, true), (Service.Get(id).MarkText, Service.Get(id).CanUnmark));
            Assert.Empty(Service.Get(id).Steps);
            Assert.DoesNotContain(Service.Reminders(), reminder => reminder.Id.StartsWith(id, StringComparison.Ordinal));

            Service.Unmark(id);
            Assert.NotEqual(TaskUrgency.Done, Find(id).Urgency);
        }
    }

    [Fact]
    public void 填了設立日期時提醒首次申報股東資訊()
    {
        _workspace.Company.Update(Company with { EstablishedOn = new DateOnly(2026, 11, 1) });

        Assert.Equal(("首次申報主要股東資訊", "2026-11-16"), (Find("shareholder_first:2026").Name, Find("shareholder_first:2026").DateText));
    }

    // 引導

    /// <summary>規格 SC-002：從第一步走到最後一步，每一步之後都重新開啟程式。</summary>
    [Fact]
    public void 從第一步走到最後一步()
    {
        AssertCurrent("collect");
        ImportCase();
        Service.MarkStep(Vat, "collect");
        AssertCurrent("check");
        Assert.Contains("7 張憑證還沒過帳", Step("check").Status);

        PostAll();
        AssertCurrent("generate");
        Generate();
        AssertCurrent("review");
        Assert.Contains(Step("review").Instructions, text => text.Contains(@"C:\ETAX\BLR\UpLoad\Default\11510", StringComparison.Ordinal));
        Assert.Contains(Step("review").Instructions, text => text.Contains("Mac Files", StringComparison.Ordinal));
        Assert.Contains(Step("review").Instructions, text => text.Contains("115/10", StringComparison.Ordinal));

        // 在 Windows，官方軟體可以和本程式在同一台電腦
        var windows = new Workspace(_database, _clock, HostSystem.Windows).Tasks.Get(Vat).Steps.Single(step => step.Code == "review").Instructions;
        Assert.Contains(windows, text => text.Contains(@"複製到 C:\ETAX\BLR\UpLoad\Default\11510", StringComparison.Ordinal));
        Assert.DoesNotContain(windows, text => text.Contains("Mac", StringComparison.Ordinal) || text.Contains("Parallels", StringComparison.Ordinal));

        Service.MarkStep(Vat, "review");
        AssertCurrent("pay");
        Assert.Equal("應繳 13,100 元", Step("pay").Status);
        Service.MarkStep(Vat, "pay");
        AssertCurrent("file");

        _workspace.VatReturns.MarkFiled("2026-10", new DateOnly(2026, 11, 5));
        AssertCurrent("receipt");
        Assert.Equal(("已申報，還差：收執聯、關帳", TaskUrgency.Finishing), (Find(Vat).StatusText, Find(Vat).Urgency));
        Assert.Null(Service.Get(Vat).MarkText);

        var receipt = _directory.File("收執聯.pdf");
        File.WriteAllText(receipt, "收件編號");
        Service.AddReceipt(Vat, receipt);
        AssertCurrent("close");
        Assert.Equal("還沒關帳：2026-09、2026-10", Step("close").Status);

        _workspace.Periods.Close("2026-09");
        _workspace.Periods.Close("2026-10");
        AssertCurrent(null);
        Assert.Equal(("已申報", TaskUrgency.Done), (Find(Vat).StatusText, Find(Vat).Urgency));
    }

    [Fact]
    public void 重新產生不同的申報檔後要重新審核()
    {
        ImportCase();
        PostAll();
        Generate();
        Service.MarkStep(Vat, "collect");
        Service.MarkStep(Vat, "review");
        Service.MarkStep(Vat, "pay");
        AssertCurrent("file");

        // 內容相同時不必重做
        _clock.Now = _clock.Now.AddMinutes(1);
        Generate();
        AssertCurrent("file");

        _workspace.Company.Update(Company with { Phone = "87654321" });
        AssertCurrent("generate");
        _clock.Now = _clock.Now.AddMinutes(1);
        Generate();
        AssertCurrent("review");
        Assert.Contains("重新審核", Step("review").Status);
        Assert.Equal(StepState.Done, Step("pay").State);

        Service.MarkStep(Vat, "review");
        AssertCurrent("file");
        Service.UnmarkStep(Vat, "review");
        AssertCurrent("review");
    }

    [Fact]
    public void 沒有憑證也不用繳稅的一期()
    {
        Service.MarkStep(Vat, "collect");

        AssertCurrent("generate");
        Assert.Equal((StepState.Done, "這一期不用繳稅", false), (Step("pay").State, Step("pay").Status, Step("pay").CanUnmark));
    }

    [Fact]
    public void 應繳金額改變後要重新確認繳稅()
    {
        ImportCase();
        PostAll();
        Generate();
        foreach (var step in new[] { "collect", "review", "pay" })
        {
            Service.MarkStep(Vat, step);
        }

        AssertCurrent("file");
        _workspace.Documents.Save(null, new DocumentInput
        {
            Type = "25", Number = "ZZ10000001", IssuedOn = new DateOnly(2026, 10, 20), Amount = 1_000, Tax = 50, CounterpartTaxId = Documents.Other,
            AccountId = AccountId("6113"), SettlementAccountId = AccountId("1113"),
        });
        PostAll();
        _clock.Now = _clock.Now.AddMinutes(1);
        Generate();
        Service.MarkStep(Vat, "review");

        AssertCurrent("pay");
        Assert.Equal("應繳 13,050 元，和之前標示繳稅時的金額不同，請確認差額", Step("pay").Status);
        Service.MarkStep(Vat, "pay");
        AssertCurrent("file");
        Service.UnmarkStep(Vat, "pay");
        AssertCurrent("pay");
    }

    /// <summary>先申報了下一期，不代表這一期已經處理：可能是漏報。</summary>
    [Fact]
    public void 漏報的期別在標示之前一直警示()
    {
        SetNow("2027-01-10 10:00");
        Generate("2026-12");
        _workspace.VatReturns.MarkFiled("2026-12", new DateOnly(2027, 1, 10));

        Assert.Equal((Vat, TaskUrgency.Overdue), (Service.List()[0].Id, Service.List()[0].Urgency));
        var detail = Service.Get(Vat);
        Assert.Contains("營業稅法第 49、50 條", detail.Alert);
        Assert.Contains("請直接在官方軟體補報", detail.Notes[^1]);
        Assert.Empty(detail.Steps);

        Service.Mark(Vat);
        Assert.Equal(TaskUrgency.Done, Find(Vat).Urgency);
        Assert.Null(Service.Get(Vat).Alert);
        Service.Unmark(Vat);
        Assert.Equal(TaskUrgency.Overdue, Find(Vat).Urgency);
    }

    /// <summary>規格 FR-010。</summary>
    [Fact]
    public void 沒有實測過的步驟都有標示()
    {
        var steps = Service.Get(Vat).Steps;

        Assert.Equal(
            ["collect", "pay", "file", "receipt"],
            steps.Where(step => step.Instructions.Any(text => text.Contains("還沒有實際", StringComparison.Ordinal))).Select(step => step.Code));
        Assert.Contains(Step("review").Instructions, text => text.Contains("11600.00", StringComparison.Ordinal));
    }

    /// <summary>離開官方軟體要全部重審，所以登錄清單與審核要在同一個程式裡依序完成。</summary>
    [Fact]
    public void 有退稅時在建檔程式依序登錄退稅清單與審核()
    {
        Assert.DoesNotContain(Service.Get(Vat).Steps.SelectMany(step => step.Instructions), text => text.Contains("退稅", StringComparison.Ordinal));
        Assert.Contains(Step("review").Instructions, text => text.Contains("營業稅離線審核程式", StringComparison.Ordinal));

        _workspace.Documents.Save(null, new DocumentInput
        {
            Type = "25", Number = "AB10000001", IssuedOn = new DateOnly(2026, 9, 10), Amount = 60_000, Tax = 3_000, CounterpartTaxId = "10000200",
            IsFixedAsset = true, AccountId = AccountId("1431"), SettlementAccountId = AccountId("1113"),
        });

        var review = Step("review").Instructions.ToList();
        int[] order = [.. new[] { "營業稅離線建檔", "匯入進銷項：", "登錄退稅清單：", "轉出退稅清單：", "審核：", "重新產生申報檔時" }
            .Select(title => review.FindIndex(text => text.Contains(title, StringComparison.Ordinal)))];
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order(), order);
        Assert.Contains("115/10", review[order[0]]);
        Assert.Contains("否則會覆蓋本程式產生的 .TXT", review[order[3]]);
        Assert.Contains("否則會覆蓋本程式產生的 .TET_U", review[order[4]]);

        // 步驟編號只有審核程式才有，退稅時不能出現
        Assert.DoesNotContain(review, text => text.Contains("營業稅離線審核程式", StringComparison.Ordinal));
        Assert.DoesNotContain(
            Service.Get(Vat).Steps.SelectMany(step => step.Instructions),
            text => new[] { "步驟一", "步驟五", "步驟六" }.Any(number => text.Contains(number, StringComparison.Ordinal)));
        Assert.Contains(Step("file").Instructions, text => text.Contains("單家申報上傳", StringComparison.Ordinal));
        Assert.Contains(Step("file").Instructions, text => text.Contains("證明文件的 PDF", StringComparison.Ordinal));
        沒有實測過的步驟都有標示();
    }

    // 收執聯

    [Fact]
    public void 收執聯屬於期別而且取消申報後仍保留()
    {
        Generate();
        _workspace.VatReturns.MarkFiled("2026-10", new DateOnly(2026, 11, 5));
        var path = _directory.File("收執聯.pdf");
        File.WriteAllText(path, "收件編號");
        Service.AddReceipt(Vat, path);
        _workspace.VatReturns.Cancel("2026-10");

        var receipt = Assert.Single(Service.Get(Vat).Receipts);
        Assert.Equal("收件編號", File.ReadAllText(_workspace.Documents.GetAttachmentPath(receipt.Id)));
        Assert.Empty(Service.Get("vat:2026-12").Receipts);

        _workspace.Documents.RemoveAttachment(receipt.Id);
        Assert.Empty(Service.Get(Vat).Receipts);
        Assert.Contains("只能附加", Assert.Throws<UserErrorException>(() => Service.AddReceipt(Vat, _database)).Message);
    }

    // 提醒

    [Fact]
    public void 每項工作在期限前三次與逾期後一次提醒()
    {
        SetNow("2026-11-02 08:00");

        var reminders = Service.Reminders().Where(reminder => reminder.Id.StartsWith(Vat, StringComparison.Ordinal)).ToList();

        Assert.Equal(
            [
                (Vat + ":10", new DateTime(2026, 11, 5, 9, 0, 0), "營業稅 2026 年 9–10 月：10 天後到期"),
                (Vat + ":5", new DateTime(2026, 11, 10, 9, 0, 0), "營業稅 2026 年 9–10 月：5 天後到期"),
                (Vat + ":1", new DateTime(2026, 11, 14, 9, 0, 0), "營業稅 2026 年 9–10 月：明天到期"),
                (Vat + ":overdue", new DateTime(2026, 11, 17, 9, 0, 0), "營業稅 2026 年 9–10 月：已逾期"),
            ],
            reminders.Select(reminder => (reminder.Id, reminder.At, reminder.Title)));
        Assert.Contains("下載媒體申報檔，申報期間產製可能要 2 到 3 天", reminders[0].Body);
        Assert.Contains("期限是 11 月 15 日", reminders[0].Body);
    }

    /// <summary>規格 SC-004。</summary>
    [Fact]
    public void 提醒和未完成的工作一致()
    {
        // 今天上午 9 點已過，10 天前的提醒不再安排
        AssertReminders();
        Assert.DoesNotContain(Service.Reminders(), reminder => reminder.Id == Vat + ":10");

        Generate();
        _workspace.VatReturns.MarkFiled("2026-10", new DateOnly(2026, 11, 5));
        Service.Mark("income_tax:2026");
        AssertReminders();
        Assert.DoesNotContain(Service.Reminders(), reminder => reminder.Id.StartsWith(Vat, StringComparison.Ordinal));

        _workspace.VatReturns.Cancel("2026-10");
        Assert.Contains(Service.Reminders(), reminder => reminder.Id == Vat + ":5");

        void AssertReminders()
        {
            var reminders = Service.Reminders();
            Assert.Equal(reminders.Count, reminders.Select(reminder => reminder.Id).Distinct().Count());
            Assert.Equal(
                Service.List().Where(item => item.Urgency is not (TaskUrgency.Done or TaskUrgency.Finishing)).Select(item => item.Id).Order(),
                reminders.Select(reminder => reminder.Id[..reminder.Id.LastIndexOf(':')]).Distinct().Order());
            Assert.All(reminders, reminder => Assert.True(reminder.At > _clock.Now.DateTime));
        }
    }

    private void AssertCurrent(string? code)
    {
        // 每次都像重新開啟程式一樣，從資料庫讀取
        _workspace = new Workspace(_database, _clock);
        var steps = Service.Get(Vat).Steps;
        Assert.Equal(["collect", "check", "generate", "review", "pay", "file", "receipt", "close"], steps.Select(step => step.Code));
        Assert.Equal(code, steps.SingleOrDefault(step => step.State == StepState.Current)?.Code);
        Assert.All(steps.TakeWhile(step => step.Code != code), step => Assert.Equal(StepState.Done, step.State));
    }

    private GuideStep Step(string code) => Service.Get(Vat).Steps.Single(step => step.Code == code);

    private TaskItem Find(string id) => Service.List().Single(item => item.Id == id);

    private void SetNow(string taiwanTime) => _clock.Now = new TestClock(taiwanTime).Now;

    private void Generate(string period = "2026-10") => _workspace.VatReturns.Generate(period, null, _directory.File("輸出"));

    private void ImportCase()
    {
        _workspace.Documents.Import(_workspace.Documents.PreviewImport(MediaFileTests.CasePath("case1_ok")));
        foreach (var item in _workspace.Documents.List().Where(item => item.StatusName == "待分類"))
        {
            var input = _workspace.Documents.Get(item.Id).Input;
            _workspace.Documents.Save(item.Id, input with { AccountId = AccountId(input.Type[0] == '3' ? "4121" : "6113"), SettlementAccountId = AccountId("1113") });
        }
    }

    private void PostAll() => _workspace.Documents.PostDrafts(_workspace.Documents.List().Select(item => item.Id));

    private string AccountId(string code) => _workspace.Accounts.List().Single(account => account.Code == code).Id;
}
