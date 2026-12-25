using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Desktop;
using EzAccounting.Tests.Tax;

namespace EzAccounting.Tests.Desktop;

/// <summary>待辦頁。公司從 2026-09-01 開始記帳，9–10 月營業稅的期限可順延到 2026-11-16。</summary>
public sealed class HomeViewTests() : WindowTest("2026-11-05 10:00")
{
    private const string Vat = "vat:2026-10";

    private static CompanyProfile Company => new("測試有限公司", new DateOnly(2026, 9, 1))
    {
        BusinessTaxId = Documents.Company, TaxRegistrationNumber = "420127777", Representative = "負責人", Filer = new TaxFiler("H", "測試", "02", "12345678"),
    };

    /// <summary>規格 SC-003：開啟後不需要任何操作就看得到。</summary>
    [AvaloniaFact]
    public async Task 逾期時一開啟就看到警示()
    {
        Now = "2026-11-17 08:00";
        var window = await OpenAsync(company: Company, startOnHome: true);

        Assert.Equal("營業稅 2026 年 9–10 月", Page<HomeViewModel>(window).Selected!.Item.Name);
        Assert.Equal("已逾期 1 天", Find<TextBlock>(window, "TaskStatus").Text);
        Assert.Contains("滯報金", Find<SelectableTextBlock>(window, "TaskAlert").Text);
        Snapshot(window, "待辦-逾期");
    }

    [AvaloniaFact]
    public async Task 依引導完成一期並從上次的步驟繼續()
    {
        var window = await OpenAsync(company: Company, startOnHome: true);
        Assert.False(Find<Border>(window, "TaskAlertBox", mustBeVisible: false).IsVisible);
        AssertCurrent(window, "收集發票");
        Snapshot(window, "待辦");
        Click(window, "MarkStepButton");
        AssertCurrent(window, "產生申報檔");

        // 重新開啟程式
        window.Close();
        window = await OpenAsync(setUp: false, startOnHome: true);
        AssertCurrent(window, "產生申報檔");

        // 前往營業稅頁時已選好這一期，預設的期別是目前進行中的 11–12 月
        Click(window, Current(window).Single(button => button.Name == "OpenPageButton"));
        var vat = Page<VatReturnViewModel>(window);
        Assert.Equal("2026-10", vat.SelectedPeriod!.Code);
        vat.Generate(Path.Combine(DataDirectory, "輸出"));

        GoHome(window);
        AssertCurrent(window, "在官方軟體審核");
        Click(window, Current(window).Single(button => button.Name == "MarkStepButton"));
        AssertCurrent(window, "上傳並標示已申報");
        Click(window, Current(window).Single(button => button.Name == "OpenPageButton"));
        Click(window, "MarkFiledButton");
        Click(window, "ConfirmButton");

        GoHome(window);
        AssertCurrent(window, "保存收執聯");
        var home = Page<HomeViewModel>(window);
        Assert.Equal(TaskUrgency.Finishing, home.Selected!.Item.Urgency);
        var receipt = Path.Combine(DataDirectory, "收執聯.pdf");
        await File.WriteAllTextAsync(receipt, "收件編號", TestContext.Current.CancellationToken);
        home.Receipts!.Add([receipt, Path.Combine(DataDirectory, "不存在.pdf")]);
        Settle(window);
        AssertCurrent(window, "關帳");
        Assert.Single(home.Receipts.Items);
        Assert.Equal("已申報，還差：關帳", home.Selected.Item.StatusText);
        Assert.Same(home.Items[0], home.Selected); // 收尾的工作排在還沒到期的前面
        Assert.Contains("不存在.pdf", Find<SelectableTextBlock>(window, "AttachmentError").Text);
        Snapshot(window, "待辦-收執聯");

        Click(window, Current(window).Single(button => button.Name == "OpenPageButton"));
        Assert.IsType<PeriodsViewModel>(Shell(window).SelectedPage);
    }

    [AvaloniaFact]
    public async Task 標示其他工作完成與取消()
    {
        var window = await OpenAsync(company: Company, startOnHome: true);
        var home = Page<HomeViewModel>(window);
        home.Selected = home.Items.Single(row => row.Item.Id == "withholding:2026");
        Settle(window);
        Assert.Contains("本程式還不支援", Find<SelectableTextBlock>(window, "TaskNotes").Text);
        Assert.Empty(home.Steps);
        Assert.Null(home.Receipts);

        Click(window, "MarkTaskButton");
        Assert.Equal(("withholding:2026", "已完成"), (home.Selected!.Item.Id, home.Selected.Item.StatusText));
        Click(window, "UnmarkTaskButton");
        Assert.Equal(TaskUrgency.Upcoming, home.Selected!.Item.Urgency);

        // 營業稅要先確認，避免誤按後不再提醒
        home.Selected = home.Items.Single(row => row.Item.Id == Vat);
        Settle(window);
        Click(window, "MarkTaskButton");
        Assert.Equal(TaskUrgency.DueSoon, home.Selected.Item.Urgency);
        Click(window, "ConfirmButton");
        Assert.Equal((Vat, TaskUrgency.Done), (home.Selected!.Item.Id, home.Selected.Item.Urgency));
    }

    /// <summary>引導裡寫的輸入方式要真的做得到。</summary>
    [AvaloniaFact]
    public async Task 繳稅可以用轉帳記錄()
    {
        var window = await OpenAsync(company: Company);
        Click(window, "NewButton");
        var vouchers = Page<VouchersViewModel>(window);
        vouchers.Editor!.SelectedMode = VoucherEditorViewModel.Modes.Single(option => option.Name == "轉帳");
        Settle(window);
        Type(window, "DescriptionBox", "繳納營業稅");
        Type(window, "AmountBox", "13100");
        Choose(window, "FromBox", "1113 銀行存款");
        Choose(window, "ToBox", "2194 應付營業稅");
        Click(window, "SaveAndPostButton");

        Assert.StartsWith("已過帳", Find<SelectableTextBlock>(window, "NoticeText").Text);
        Assert.Contains(OpenWorkspace().Tasks.Get(Vat).Steps.Single(step => step.Code == "pay").Instructions, text => text.Contains("「轉帳」：從銀行存款轉到「2194 應付營業稅」", StringComparison.Ordinal));
    }

    // 提醒

    [AvaloniaFact]
    public async Task 按下開啟提醒後才詢問並安排()
    {
        var window = await OpenAsync(company: Company, startOnHome: true, isTestData: false);
        Assert.Equal((0, null), (Scheduler.RequestCount, Scheduler.Scheduled));

        Click(window, "TurnOnRemindersButton");
        Assert.Equal(1, Scheduler.RequestCount);
        Assert.Equal(OpenWorkspace().Tasks.Reminders(), Scheduler.Scheduled);
        Assert.False(Find<Border>(window, "TurnOnReminders", mustBeVisible: false).IsVisible);
        Assert.Contains("提醒已開啟", Find<TextBlock>(window, "ReminderStatus").Text);

        // 申報與取消都會重新安排
        var vat = Shell(window).Pages.OfType<VatReturnViewModel>().Single();
        vat.ShowPeriod("2026-10");
        vat.Generate(Path.Combine(DataDirectory, "輸出"));
        Assert.Contains(Scheduler.Scheduled!, reminder => reminder.Id == Vat + ":5");
        vat.MarkFiledCommand.Execute(null);
        vat.ConfirmCommand.Execute(null);
        Settle(window);
        Assert.DoesNotContain(Scheduler.Scheduled!, reminder => reminder.Id.StartsWith(Vat, StringComparison.Ordinal));
        vat.CancelFilingCommand.Execute(null);
        vat.ConfirmCommand.Execute(null);
        Settle(window);
        Assert.Contains(Scheduler.Scheduled!, reminder => reminder.Id == Vat + ":5");
    }

    [AvaloniaFact]
    public async Task 每次開啟都重新安排()
    {
        Scheduler.Access = ReminderAccess.Allowed;
        await OpenAsync(company: Company, isTestData: false);

        Assert.Equal(0, Scheduler.RequestCount);
        Assert.Equal(OpenWorkspace().Tasks.Reminders(), Scheduler.Scheduled);
    }

    [AvaloniaTheory]
    [InlineData(ReminderAccess.Denied, "系統設定 › 通知")]
    [InlineData(ReminderAccess.Unavailable, "不能使用系統通知")]
    [InlineData(ReminderAccess.NotAsked, "系統沒有完成詢問")]
    public async Task 不能通知時說明原因(ReminderAccess answer, string text)
    {
        Scheduler.Answer = answer;
        var window = await OpenAsync(company: Company, startOnHome: true, isTestData: false);

        Click(window, "TurnOnRemindersButton");

        Assert.Contains(text, Find<TextBlock>(window, "ReminderStatus").Text);
        Assert.Null(Scheduler.Scheduled);
        Click(window, "MarkStepButton");
        AssertCurrent(window, "產生申報檔");
    }

    [AvaloniaFact]
    public async Task 一次失敗不影響之後的安排()
    {
        (Scheduler.Access, Scheduler.Failure) = (ReminderAccess.Allowed, new InvalidOperationException("測試"));
        var window = await OpenAsync(company: Company, startOnHome: true, isTestData: false);
        Assert.Contains("提醒安排失敗", Find<TextBlock>(window, "ReminderStatus").Text);
        Assert.Null(Scheduler.Scheduled);

        await Page<HomeViewModel>(window).Reminders.UpdateAsync();

        Assert.Equal(OpenWorkspace().Tasks.Reminders(), Scheduler.Scheduled);
    }

    /// <summary>規格 FR-016：測試資料的提醒會取代正式資料的，所以完全不可接觸系統。</summary>
    [AvaloniaFact]
    public async Task 測試資料不安排提醒()
    {
        Scheduler.Access = ReminderAccess.Allowed;
        var window = await OpenAsync(company: Company, startOnHome: true);
        Page<HomeViewModel>(window).MarkCommand.Execute(null);
        Page<HomeViewModel>(window).ConfirmCommand.Execute(null);
        await Page<HomeViewModel>(window).Reminders.TurnOnCommand.ExecuteAsync(null);
        Settle(window);

        Assert.Equal(0, Scheduler.CallCount);
        Assert.Contains("測試資料", Find<TextBlock>(window, "ReminderStatus").Text);
    }

    [AvaloniaFact]
    public async Task 最小視窗下每一項工作都放得下()
    {
        var window = await OpenAsync(company: Company, startOnHome: true, isTestData: false);
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Settle(window);
        var home = Page<HomeViewModel>(window);
        Assert.Equal(10, home.Items.Count);
        foreach (var row in home.Items.ToList())
        {
            home.Selected = row;
            foreach (var expander in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Expander>())
            {
                expander.IsExpanded = true;
            }

            Settle(window);
            AssertFits(window, row.Item.Name);
        }

        home.Selected = home.Items[0];
        Settle(window);
        Snapshot(window, "待辦-最小");
    }

    private static void GoHome(MainWindow window)
    {
        Shell(window).SelectedPage = Shell(window).Pages[0];
        Settle(window);
    }

    private static void AssertCurrent(MainWindow window, string name) => Assert.Equal(name, Page<HomeViewModel>(window).Steps.Single(row => row.IsCurrent).Step.Name);

    /// <summary>目前步驟的按鈕。</summary>
    private static IEnumerable<Button> Current(MainWindow window) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Button>()
            .Where(button => button.IsEffectivelyVisible && button.DataContext is StepRow { IsCurrent: true } && button.Name is not null);
}
