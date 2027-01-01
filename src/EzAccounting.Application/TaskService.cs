using System.Globalization;
using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tax;

namespace EzAccounting.Application;

/// <summary>工作的狀態，依清單的排列順序。</summary>
public enum TaskUrgency
{
    /// <summary>超過順延後的期限還沒完成。</summary>
    Overdue,

    /// <summary>10 天內到期。</summary>
    DueSoon,

    /// <summary>已經申報，只剩收執聯或關帳。</summary>
    Finishing,

    Upcoming,

    Done,
}

/// <param name="Id">工作與期間，例如 vat:2026-10。</param>
/// <param name="Period">營業稅為期別，例如 2026-10；其餘為年度。</param>
/// <param name="IsFiling">營業稅，有逐步的引導。</param>
public sealed record TaskItem(string Id, string Period, string Name, string DateText, string StatusText, TaskUrgency Urgency, bool IsFiling);

/// <summary>步驟要到哪一頁操作。</summary>
public enum GuidePage
{
    None,
    Documents,
    VatReturn,
    Periods,
}

public enum StepState
{
    Done,

    /// <summary>建議現在做的一步：第一個還沒完成的步驟。</summary>
    Current,

    Pending,
}

/// <param name="Status">由資料判斷的目前狀況；沒有時為空字串。</param>
/// <param name="CanMark">由使用者標示完成，而且還沒標示。</param>
/// <param name="CanUnmark">使用者標示過，可以取消。</param>
public sealed record GuideStep(
    string Code, int Number, string Name, StepState State, string Status, IReadOnlyList<string> Instructions, GuidePage Page, bool CanMark, bool CanUnmark);

/// <param name="Alert">逾期或最後一天的警示；沒有時為 null。</param>
/// <param name="Steps">只有營業稅有步驟。</param>
/// <param name="MarkText">標示完成的按鈕文字；不能標示時為 null。</param>
/// <param name="CanUnmark">使用者標示過整件工作，可以取消。</param>
public sealed record TaskDetail(
    TaskItem Item, string DueText, string? Alert, IReadOnlyList<string> Notes, IReadOnlyList<GuideStep> Steps, string? MarkText, bool CanUnmark,
    IReadOnlyList<AttachmentItem> Receipts);

/// <summary>稅務期限、申報引導與提醒。</summary>
public sealed class TaskService
{
    private const int DueSoonDays = 10;
    private const string Done = "done";
    private const string Elsewhere = "elsewhere";
    private const string Pay = "pay";

    /// <summary>實測過的官方軟體版本，見 docs/vat-filing/README.md。</summary>
    private const string TestedVersion = "11600.00";

    private const string NotTested = "這一步依官方說明整理，還沒有實際操作驗證過，請以官方軟體的畫面為準。";

    private const string TooEarlyNote =
        "已經用本程式申報過更晚的期別，這一期不能再用本程式產生申報檔。還沒申報時，請直接在官方軟體補報；申報完成後，按「已用其他方式申報」。";

    private static readonly IReadOnlyDictionary<TaxTask, string> Codes = new Dictionary<TaxTask, string>
    {
        [TaxTask.Vat] = "vat",
        [TaxTask.ShareholderFirst] = "shareholder_first",
        [TaxTask.Shareholder] = "shareholder",
        [TaxTask.Withholding] = "withholding",
        [TaxTask.IncomeTax] = "income_tax",
        [TaxTask.ProvisionalTax] = "provisional_tax",
    };

    private readonly Ledger _ledger;
    private readonly TimeProvider _timeProvider;
    private readonly VatReturnService _vatReturns;
    private readonly HostSystem _host;
    private readonly Action _changed;

    internal TaskService(Ledger ledger, TimeProvider timeProvider, VatReturnService vatReturns, HostSystem host, Action changed)
    {
        _host = host;
        _changed = changed;
        _ledger = ledger;
        _timeProvider = timeProvider;
        _vatReturns = vatReturns;
    }

    private DateOnly Today => TaiwanDate.Today(_timeProvider);

    /// <summary>未來一年的行事曆：最急的在前，已完成的在最後，由新到舊。</summary>
    public IReadOnlyList<TaskItem> List() => UserErrorException.Translate(() =>
        States().OrderBy(state => state.Item.Urgency)
            .ThenBy(state => state.Item.Urgency == TaskUrgency.Done ? -state.Deadline.DueOn.DayNumber : state.Deadline.DueOn.DayNumber)
            .Select(state => state.Item).ToList());

    public TaskDetail Get(string id) => UserErrorException.Translate(() =>
    {
        var state = States().SingleOrDefault(state => state.Item.Id == id) ?? throw new UserErrorException("這項工作已經不在行事曆上。");
        var deadline = state.Deadline;
        var isPending = state.Item.Urgency is not (TaskUrgency.Done or TaskUrgency.Finishing);
        return new TaskDetail(
            state.Item, DueText(deadline), isPending ? Alert(deadline) : null, [.. Notes(deadline.Task), .. isPending && state.IsTooEarly ? [TooEarlyNote] : Array.Empty<string>()],
            deadline.Task == TaxTask.Vat && !state.IsMarked && !state.IsTooEarly ? Steps(AccountingMonth.Parse(deadline.Period)) : [],
            !isPending ? null : deadline.Task == TaxTask.Vat ? "已用其他方式申報" : "標示完成", state.IsMarked,
            deadline.Task == TaxTask.Vat ? Receipts(AccountingMonth.Parse(deadline.Period)) : []);
    });

    /// <summary>標示整件工作完成。</summary>
    public void Mark(string id) => UserErrorException.Translate(() =>
    {
        var (task, period) = Parse(id);
        _ledger.TaskSteps.Complete(task, period, WholeStep(task));
        _changed();
    });

    public void Unmark(string id) => UserErrorException.Translate(() =>
    {
        var (task, period) = Parse(id);
        _ledger.TaskSteps.Clear(task, period, WholeStep(task));
        _changed();
    });

    public void MarkStep(string id, string step) => UserErrorException.Translate(() =>
    {
        var (task, period) = Parse(id);
        _ledger.TaskSteps.Complete(task, period, StepKey(period, step));
    });

    public void UnmarkStep(string id, string step) => UserErrorException.Translate(() =>
    {
        var (task, period) = Parse(id);
        _ledger.TaskSteps.Clear(task, period, StepKey(period, step));
    });

    /// <summary>繳稅要連同金額一起記錄，應繳金額改變後才會變回未完成。</summary>
    private string StepKey(string period, string step) => step == Pay ? PayKey(_vatReturns.Get(period).Payable) : step;

    private static string PayKey(decimal payable) => string.Create(CultureInfo.InvariantCulture, $"{Pay}:{payable:0}");

    /// <summary>附上收執聯或繳款證明。</summary>
    public void AddReceipt(string id, string path) =>
        UserErrorException.Translate(() => _ledger.Attachments.AddToFiling(AccountingMonth.Parse(Parse(id).Period), path));

    /// <summary>還沒完成的工作要安排的通知。</summary>
    public IReadOnlyList<Reminder> Reminders() => UserErrorException.Translate(() => ReminderPlan.Create(
        States().Where(state => state.Item.Urgency is not (TaskUrgency.Done or TaskUrgency.Finishing)).Select(state => (state.Item, state.Deadline)),
        _timeProvider.GetLocalNow().DateTime));

    /// <param name="IsMarked">使用者標示過整件工作完成。</param>
    /// <param name="IsTooEarly">早於第一次用本程式申報的期別，不能再用本程式申報。</param>
    private sealed record TaskState(TaxDeadline Deadline, TaskItem Item, bool IsMarked, bool IsTooEarly);

    private static (string Task, string Period) Parse(string id) => id.Split(':') is [var task, var period] && Codes.Values.Contains(task)
        ? (task, period)
        : throw new ArgumentException($"不是工作的代碼：{id}", nameof(id));

    private static string WholeStep(string task) => task == Codes[TaxTask.Vat] ? Elsewhere : Done;

    private List<TaskState> States()
    {
        var company = _ledger.Company.Find() ?? throw new UserErrorException("請先設定公司資料。");
        var marked = _ledger.TaskSteps.List().Where(step => step.Step == WholeStep(step.Task)).Select(step => (step.Task, step.Period)).ToHashSet();
        var returns = _ledger.Returns.List();
        var filed = returns.Where(item => item.Status == VatReturnStatus.Filed).Select(item => item.Period).ToHashSet();
        var generated = returns.GroupBy(item => item.Period).Where(items => items.Last().Status == VatReturnStatus.Generated).Select(items => items.Key).ToHashSet();
        var receipts = _ledger.Attachments.FilingPeriods();
        var closed = _ledger.Periods.List().Where(period => period.IsClosed).Select(period => period.Month).ToHashSet();
        return
        [
            .. TaxCalendar.List(company.OpenedOn, company.EstablishedOn, Today.AddYears(1)).Select(deadline =>
            {
                var isMarked = marked.Contains((Codes[deadline.Task], deadline.Period));

                // 申報過較晚的期別後，本程式不能再產生更早的申報檔。可能是漏報，所以逾期警示要保留到使用者標示為止
                var isTooEarly = deadline.Task == TaxTask.Vat && filed.Count > 0 && AccountingMonth.Parse(deadline.Period) < filed.Min();
                var (status, urgency) = isMarked ? (deadline.Task == TaxTask.Vat ? "已用其他方式申報" : "已完成", TaskUrgency.Done)
                    : deadline.Task == TaxTask.Vat ? VatStatus(AccountingMonth.Parse(deadline.Period), deadline)
                    : PendingStatus(deadline);
                return new TaskState(deadline, new TaskItem(
                    $"{Codes[deadline.Task]}:{deadline.Period}", deadline.Period, Name(deadline), $"{deadline.DueOn:yyyy-MM-dd}", status, urgency, deadline.Task == TaxTask.Vat), isMarked, isTooEarly);
            }),
        ];

        (string Status, TaskUrgency Urgency) VatStatus(AccountingMonth period, TaxDeadline deadline)
        {
            if (filed.Contains(period))
            {
                string[] missing =
                [
                    .. receipts.Contains(period) ? Array.Empty<string>() : ["收執聯"],
                    .. MonthsOf(period, company.OpenedOn).All(closed.Contains) ? Array.Empty<string>() : ["關帳"],
                ];
                return missing.Length == 0 ? ("已申報", TaskUrgency.Done) : ($"已申報，還差：{string.Join('、', missing)}", TaskUrgency.Finishing);
            }

            var (status, urgency) = PendingStatus(deadline);
            return period.LastDay >= Today ? ("期別進行中", TaskUrgency.Upcoming) : (generated.Contains(period) ? $"{status}，已產生申報檔" : status, urgency);
        }
    }

    private (string Status, TaskUrgency Urgency) PendingStatus(TaxDeadline deadline)
    {
        var days = deadline.DueOn.DayNumber - Today.DayNumber;
        return Today > deadline.ExtendedDueOn ? ($"已逾期 {Today.DayNumber - deadline.ExtendedDueOn.DayNumber} 天", TaskUrgency.Overdue)
            : days < 0 || Today == deadline.ExtendedDueOn ? ("今天是最後一天", TaskUrgency.DueSoon)
            : days == 0 ? ("今天到期", TaskUrgency.DueSoon)
            : ($"還有 {days} 天", days <= DueSoonDays ? TaskUrgency.DueSoon : TaskUrgency.Upcoming);
    }

    /// <summary>
    /// 退稅時的審核步驟。登錄退稅清單與四道審核都在建檔程式完成：它和審核程式不能同時開啟，而且離開任何一個都會清除審核紀錄。
    /// 2026-12-26 用案例 9 實測，結果見 docs/vat-filing/README.md。
    /// </summary>
    private static string[] RefundReview(AccountingMonth period) =>
    [
        $"這一期有固定資產退稅，請全程使用桌面的「營業稅離線建檔(UTF8)」，所屬年月輸入 {period.Year - 1911}/{period.Month:00}。登錄退稅清單、審核和上傳都在這裡完成，中途離開會清除審核紀錄。",
        "匯入進銷項：從選單「媒體檔匯入」選「進銷項資料」，勾選統一編號後按「確定」。詢問是否取代全部進銷項資料時，選「Yes」。",
        "登錄退稅清單：在流程圖按「固定資產退稅資料登錄」。詢問是否由進項固定資產扣抵資料帶入時，選「Yes」，再和「營業稅」頁的清單核對號碼、金額與稅額，補上開立日、名稱、數量與用途，按「修改」存檔。",
        "轉出退稅清單：從選單「申報資料作業」→「固定資產退稅資料建檔」選「固定資產退稅資料轉檔作業」。視窗預設勾選「進銷項資料轉檔」，請取消，只勾「固定資產退稅資料轉檔」，否則會覆蓋本程式產生的 .TXT。轉出後，同一個資料夾裡會有「統一編號.T08_U」。",
        "審核：在流程圖依序執行「進銷審核」、「零稅率、固定資產退稅資料審核」（選固定資產退稅資料審核）、「申報書審核」、「勾稽審核」，每一步都要先勾選統一編號。不要執行「申報書轉出」，否則會覆蓋本程式產生的 .TET_U。",
        "之後重新產生申報檔時，除了重新匯入，還要自行更正退稅清單並再轉出一次。重新匯入不會更新已登錄的清單。",
    ];

    private static IEnumerable<AccountingMonth> MonthsOf(AccountingMonth period, DateOnly openedOn) =>
        new[] { period.AddMonths(-1), period }.Where(month => month.LastDay >= openedOn);

    private static string Name(TaxDeadline deadline) => deadline.Task switch
    {
        TaxTask.Vat => $"營業稅 {FilingPeriods.Name(AccountingMonth.Parse(deadline.Period))}",
        TaxTask.ShareholderFirst => "首次申報主要股東資訊",
        TaxTask.Shareholder => $"主要股東資訊 {deadline.Period} 年度",
        TaxTask.Withholding => $"扣繳憑單 {deadline.Period} 年度",
        TaxTask.IncomeTax => $"營所稅結算 {deadline.Period} 年度",
        TaxTask.ProvisionalTax => $"營所稅暫繳 {deadline.Period} 年度",
        _ => throw new ArgumentOutOfRangeException(nameof(deadline)),
    };

    private static string DueText(TaxDeadline deadline) => deadline.DueOn == deadline.ExtendedDueOn
        ? $"法定期限 {deadline.DueOn:yyyy-MM-dd}（遇國定假日可能順延）"
        : $"法定期限 {deadline.DueOn:yyyy-MM-dd}（{(deadline.DueOn.DayOfWeek == DayOfWeek.Saturday ? "週六" : "週日")}），可順延到 {deadline.ExtendedDueOn:yyyy-MM-dd}"
            + (deadline.DueOn.DayOfWeek == DayOfWeek.Saturday ? " 上午" : "");

    private string? Alert(TaxDeadline deadline)
    {
        if (Today > deadline.ExtendedDueOn)
        {
            var text = $"已超過期限 {Today.DayNumber - deadline.ExtendedDueOn.DayNumber} 天，請盡快補辦。";
            return deadline.Task == TaxTask.Vat
                ? text + "逾期未滿 30 日會加徵滯報金（1,200 到 12,000 元），超過 30 日改為怠報金（3,000 到 30,000 元），沒有稅額也會罰；有應繳稅額時另外加徵滯納金（營業稅法第 49、50 條）。"
                : text;
        }

        return Today >= deadline.DueOn ? $"{PendingStatus(deadline).Status}，請立刻處理。" : null;
    }

    private static IReadOnlyList<string> Notes(TaxTask task) => task switch
    {
        TaxTask.Vat => ["每兩個月申報一次。整期沒有銷售也沒有進項，仍然要申報（營業稅法第 35 條）。"],
        TaxTask.ShareholderFirst =>
        [
            "公司設立後 15 日內，到「公司負責人及主要股東資訊申報平臺」（ctp.tdcc.com.tw）申報董事、經理人，以及持股或出資超過 10% 的股東。一人公司也要申報。",
            "之後資料有變動時，要在 15 日內申報變動。",
            "本程式不支援這項申報，只提醒期限。完成後請標示完成。",
        ],
        TaxTask.Shareholder =>
        [
            "每年 3 月 1 日到 31 日，到「公司負責人及主要股東資訊申報平臺」（ctp.tdcc.com.tw）申報截至前一年 12 月 31 日的資料。",
            "今年 1 月 1 日到 3 月 31 日已經申報過變動時，不必再做年度申報。",
            "本程式不支援這項申報，只提醒期限。完成後請標示完成。",
        ],
        TaxTask.Withholding =>
        [
            "前一年有給付薪資、租金、執行業務報酬或股利等所得時才需要，每年 1 月底前申報（所得稅法第 92 條）。1 月有連續 3 日以上的國定假日時，延到 2 月 5 日。",
            "平時有扣繳稅款時，要在次月 10 日前繳納。",
            "本程式還不支援，請使用國稅局的申報軟體。不需要申報或完成後，請標示完成。",
        ],
        TaxTask.IncomeTax =>
        [
            "每年 5 月 1 日到 31 日申報上一年度的營利事業所得稅，並辦理未分配盈餘申報（所得稅法第 71、102-2 條）。",
            "本程式還不支援，請使用國稅局的申報軟體。完成後請標示完成。",
        ],
        TaxTask.ProvisionalTax =>
        [
            "每年 9 月 1 日到 30 日，預先繳納上一年度應納稅額的一半（所得稅法第 67 條）。上一年度沒有應納稅額時，沒有稅款要繳。",
            "本程式還不支援，請使用國稅局的申報軟體。不需要繳納或完成後，請標示完成。",
        ],
        _ => [],
    };

    private IReadOnlyList<AttachmentItem> Receipts(AccountingMonth period) =>
        [.. _ledger.Attachments.ListForFiling(period).Select(DocumentService.ToItem)];

    private IReadOnlyList<GuideStep> Steps(AccountingMonth period)
    {
        var view = _vatReturns.Get(period.ToString());
        var sources = _ledger.Returns.Sources(period);
        var isFiled = sources.Current?.Status == VatReturnStatus.Filed;
        var isGenerated = isFiled || view.CanMarkFiled;
        var unposted = sources.Documents.Count(stored => stored.Document.NeedsVoucher && !stored.IsPosted);
        var marked = _ledger.TaskSteps.List().Where(step => step.Task == Codes[TaxTask.Vat] && step.Period == period.ToString())
            .ToDictionary(step => step.Step, step => step.CompletedAt);
        var hasReceipts = _ledger.Attachments.ListForFiling(period).Count > 0;
        var openMonths = MonthsOf(period, _ledger.Company.Find()!.OpenedOn)
            .Except(_ledger.Periods.List().Where(item => item.IsClosed).Select(item => item.Month)).ToList();
        var folder = string.Create(CultureInfo.InvariantCulture, $"{period.Year - 1911}{period.Month:00}");
        var hasRefund = view.Refund > 0;

        // 審核的是舊檔案時要重做
        var isReviewed = marked.TryGetValue("review", out var reviewedAt) && isGenerated && reviewedAt >= sources.Current!.GeneratedAt;
        var isPaid = marked.ContainsKey(PayKey(view.Payable));
        var wasPaid = marked.Keys.Any(step => step.StartsWith($"{Pay}:", StringComparison.Ordinal));
        (string Code, string Name, bool IsDone, string Status, bool IsManual, GuidePage Page, string[] Instructions)[] steps =
        [
            ("collect", "收集發票", isFiled || marked.ContainsKey("collect"), $"這一期已登錄 {sources.Documents.Count} 張憑證", !isFiled, GuidePage.Documents,
            [
                "登入財政部「電子發票整合服務平台」（www.einvoice.nat.gov.tw）的營業人功能，下載這一期進項與銷項的媒體申報檔（.TXT）。申報期間要等平台產生檔案，估計 2 到 3 天，請提早下載。",
                "在「憑證」頁按「匯入…」，選擇下載的檔案。",
                "平台上沒有的憑證，例如紙本發票、水電費單據、購買國外勞務，在「憑證」頁按「新增」輸入。",
                "這一期完全沒有憑證時，直接標示完成。",
                "平台的操作畫面與等候時間還沒有實際驗證過，請以平台的說明為準。",
            ]),
            ("check", "檢查憑證", isFiled || (view.Problems.Count == 0 && unposted == 0),
                isFiled ? "" : string.Join('\n', [.. view.Problems, .. view.Warnings]), false, unposted > 0 ? GuidePage.Documents : GuidePage.VatReturn,
            [
                "在「憑證」頁把每張憑證分類並過帳。",
                "在「營業稅」頁核對各欄金額，並處理列出的問題與提醒。按任何一列可以看組成它的憑證。",
            ]),
            ("generate", "產生申報檔", isGenerated, isFiled ? "" : view.StatusName, false, GuidePage.VatReturn,
            [
                $"在「營業稅」頁按「產生申報檔…」並選擇資料夾，會得到 {folder} 資料夾，裡面有 .TXT 與 .TET_U 兩個檔案。",
            ]),
            ("review", "在官方軟體審核", isFiled || isReviewed,
                !isFiled && marked.ContainsKey("review") && !isReviewed ? "之前審核的檔案已經不是最新的，請用新的檔案重新審核" : "", !isFiled && isGenerated, GuidePage.None,
            [
                $"第一次使用時，在 Windows 從「財政部電子申報繳稅服務網」（tax.nat.gov.tw）下載並安裝營業稅申報軟體，再到「{(hasRefund ? "營業人資料登錄" : "營業人基本資料建檔")}」新增公司。",
                _host == HostSystem.Windows
                    ? $@"把兩個檔案複製到 C:\ETAX\BLR\UpLoad\Default\{folder}（沒有這個資料夾時自行建立）。官方軟體裝在另一台電腦時，用隨身碟複製，用完請從隨身碟刪除。"
                    : $@"把兩個檔案複製到 Windows 的 C:\ETAX\BLR\UpLoad\Default\{folder}（沒有這個資料夾時自行建立）。使用 Parallels 時，可以從 Windows 桌面的「Mac Files」找到 Mac 上的檔案。",
                .. hasRefund ? RefundReview(period) :
                [
                    $"開啟桌面的「營業稅離線審核程式(UTF8)」，所屬年月輸入 {period.Year - 1911}/{period.Month:00}。",
                    "依序執行步驟一（進銷項審核）、步驟二（統計表）、步驟三（申報書審核）、步驟四（勾稽審核），每一步都要先勾選統一編號。",
                ],
                "出現錯誤時，請回到本程式更正並重新產生，不要直接在官方軟體修改，帳上的金額才會一致。",
                $"以上步驟以申報軟體 {TestedVersion} 版實測過，改版後畫面可能不同。",
            ]),
            (Pay, "繳稅", view.Payable == 0 || isPaid,
                view.Payable == 0 ? "這一期不用繳稅"
                    : string.Create(CultureInfo.InvariantCulture, $"應繳 {view.Payable:#,0} 元{(!isPaid && wasPaid ? "，和之前標示繳稅時的金額不同，請確認差額" : "")}"),
                view.Payable != 0, GuidePage.None,
            [
                .. hasRefund ? ["這一期退稅，沒有應繳稅額。官方軟體的流程圖在上傳之前還有「繳稅方式登錄」。"] : new[]
                {
                    "在官方軟體的步驟五（繳稅方式登錄）選擇方式，預設是網際網路繳稅。已經先到銀行或超商繳納時，選「已赴代收稅款機構繳納」。",
                    "標示已申報後，在「傳票」頁新增「轉帳」：從銀行存款轉到「2194 應付營業稅」，記下這筆繳款。",
                },
                NotTested,
            ]),
            ("file", "上傳並標示已申報", isFiled, isFiled ? view.StatusName : "", false, GuidePage.VatReturn,
            [
                $"{(hasRefund ? "在審核用的「營業稅離線建檔」執行「單家申報上傳」" : "在官方軟體執行步驟六（申報上傳）")}，需要工商憑證或報稅網站的密碼。密碼只在官方軟體輸入，本程式不會詢問，也不會保存。",
                "審核和上傳要在同一次開啟內完成。關閉過官方軟體時，要重新審核才能上傳。",
                .. hasRefund ? ["這一期有固定資產退稅，要在申報期限內上傳證明文件的 PDF。官方軟體審核時也提醒，要一併檢附固定資產退稅清單。"] : Array.Empty<string>(),
                "上傳成功後，回到「營業稅」頁按「標示已申報」。",
                NotTested,
            ]),
            ("receipt", "保存收執聯", hasReceipts, "", false, GuidePage.None,
            [
                "在官方軟體列印申報書（上面有收件編號），存成 PDF，和繳款證明一起附在下方。",
                NotTested,
            ]),
            ("close", "關帳", openMonths.Count == 0, openMonths.Count == 0 ? "" : $"還沒關帳：{string.Join('、', openMonths)}", false, GuidePage.Periods,
            [
                "在「關帳」頁關閉這一期的月份，避免之後誤改。關帳後無法重新開放，請先確認銀行往來等其他傳票都已輸入。",
            ]),
        ];

        var current = Array.FindIndex(steps, step => !step.IsDone);
        return
        [
            .. steps.Select((step, index) => new GuideStep(
                step.Code, index + 1, step.Name, step.IsDone ? StepState.Done : index == current ? StepState.Current : StepState.Pending,
                step.Status, step.Instructions, step.Page, step.IsManual && !step.IsDone, step.IsManual && step.IsDone)),
        ];
    }
}
