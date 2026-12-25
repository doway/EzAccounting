using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using EzAccounting.Application;
using EzAccounting.Desktop;
using EzAccounting.Tests.Tax;

namespace EzAccounting.Tests.Desktop;

/// <summary>報表頁與待辦頁的概況。今天固定為 2026-04-20，帳務從 2026-01-15 開始。</summary>
public sealed class ReportsViewTests() : WindowTest("2026-04-20 09:00")
{
    [AvaloniaFact]
    public async Task 從損益表一路點到憑證的附件()
    {
        var window = await OpenReportsAsync();
        var reports = Page<ReportsViewModel>(window);
        Assert.Equal(("損益表", "今年", "2026-01", "2026-04"), (reports.SelectedKind!.Name, reports.SelectedPreset!.Name, reports.From, reports.To));
        Assert.False(Find<Button>(window, "BackButton", mustBeVisible: false).IsVisible);
        Snapshot(window, "報表-損益表");

        Tap(window, "6113 文具用品");
        Assert.Equal((ReportKind.GeneralLedger, "6113 文具用品"), (reports.SelectedKind!.Kind, reports.SelectedAccount!.Name));
        Snapshot(window, "報表-總分類帳");

        Tap(window, "印表機墨水");
        var vouchers = Page<VouchersViewModel>(window);
        Assert.True(vouchers.IsDetailVisible);
        Assert.Contains(vouchers.DetailLines, line => line == new LineDisplay("6113 文具用品", "1,000", "", line.Memo));
        Assert.NotNull(vouchers.Attachments);

        // 回到報表時還在同一張，也可以返回損益表
        Shell(window).SelectedPage = reports;
        Settle(window);
        Assert.Equal(ReportKind.GeneralLedger, reports.Report!.Request.Kind);
        Assert.Contains("印表機墨水", reports.SelectedLine!.Row.Cells[2].Text);
        Click(window, "BackButton");
        Assert.Equal(ReportKind.IncomeStatement, reports.Report!.Request.Kind);
        Assert.False(reports.BackCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task 傳票頁有沒存檔的內容時不會離開報表()
    {
        var window = await OpenReportsAsync();
        var (shell, reports) = (Shell(window), Page<ReportsViewModel>(window));
        var vouchers = shell.Pages.OfType<VouchersViewModel>().Single();
        shell.SelectedPage = vouchers;
        Settle(window);
        Click(window, "NewButton");
        vouchers.Editor!.Description = "輸入到一半";
        shell.SelectedPage = reports;
        reports.SelectedKind = ReportsViewModel.Kinds.Single(option => option.Kind == ReportKind.Journal);
        Settle(window);

        Tap(window, "印表機墨水");

        Assert.Same(reports, shell.SelectedPage);
        Assert.Contains("沒存檔", Find<SelectableTextBlock>(window, "ErrorText").Text);
        Assert.Equal("輸入到一半", vouchers.Editor!.Description);
        Assert.NotNull(reports.Report);
    }

    [AvaloniaFact]
    public async Task 選擇期間與比較()
    {
        var window = await OpenReportsAsync();
        var reports = Page<ReportsViewModel>(window);
        reports.SelectedPreset = reports.Presets.Single(preset => preset.Name == "上月");
        Assert.Equal(("2026-03", "2026-03", ReportComparison.PreviousPeriod), (reports.From, reports.To, reports.SelectedComparison!.Comparison));
        Assert.Equal("2026 年 2 月", reports.Report!.Columns[2].Name);

        reports.From = "2026-04";
        Settle(window);
        Assert.Contains("不能早於", Find<SelectableTextBlock>(window, "ErrorText").Text);
        Assert.False(Find<ScrollViewer>(window, "ReportScroll", mustBeVisible: false).IsVisible);
        Assert.False(Find<Button>(window, "PdfButton").IsEnabled);

        reports.To = "2026-04";
        Settle(window);
        Assert.Equal(("本月", (string?)null), (reports.SelectedPreset!.Name, reports.Error));
        reports.SelectedComparison = ReportsViewModel.Comparisons[0];
        Assert.Equal("2025 年 4 月", reports.Report!.Columns[2].Name);
        reports.From = "2026-02";
        Assert.Null(reports.SelectedPreset);
    }

    [AvaloniaFact]
    public async Task 匯出的內容和畫面相同()
    {
        var window = await OpenReportsAsync();
        var reports = Page<ReportsViewModel>(window);
        foreach (var kind in ReportsViewModel.Kinds)
        {
            reports.SelectedKind = kind;
            var path = Path.Combine(Environment.GetEnvironmentVariable("EZACCOUNTING_SNAPSHOT_DIR") ?? DataDirectory, reports.Report!.FileName);
            reports.Export(path + ".csv", isPdf: false);
            Assert.Equal($"已匯出：{path}.csv", reports.Notice);
            Assert.Equal(ReportFile.Csv(reports.Report), File.ReadAllBytes(path + ".csv"));
            reports.Export(path + ".pdf", isPdf: true);
            Assert.Equal("%PDF"u8.ToArray(), File.ReadAllBytes(path + ".pdf")[..4]);
        }

        reports.Export(Path.Combine(DataDirectory, "沒有", "a.pdf"), isPdf: true);
        Assert.Contains("無法匯出報表", reports.Error);
        Assert.NotNull(reports.Report);
    }

    [AvaloniaFact]
    public async Task 每一種報表都放得下()
    {
        var window = await OpenReportsAsync(capital: 1_234_567_890.12m);
        var reports = Page<ReportsViewModel>(window);
        foreach (var isSmall in new[] { false, true })
        {
            if (isSmall)
            {
                (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
            }

            foreach (var kind in ReportsViewModel.Kinds)
            {
                reports.SelectedKind = kind;
                Settle(window);
                Snapshot(window, $"報表-{kind.Name}-{(isSmall ? "最小" : "預設")}");
                Assert.True(Find<ListBox>(window, "ReportList").Bounds.Height > 120, $"{kind.Name}的清單太矮");

                // 太寬時可以左右捲動，每一列都有足夠的寬度
                var scroll = Find<ScrollViewer>(window, "ReportScroll");
                foreach (var text in scroll.GetVisualDescendants().OfType<ReportRowView>().SelectMany(row => row.Children.OfType<TextBlock>()))
                {
                    Assert.True(text.DesiredSize.Width <= text.Bounds.Width + text.Margin.Left + text.Margin.Right + 0.5, $"{kind.Name}：{text.Text} 被截斷");
                    Assert.True(text.TranslatePoint(new Point(text.Bounds.Width, 0), scroll)!.Value.X <= scroll.Extent.Width + 0.5, $"{kind.Name}：{text.Text} 超出範圍");
                }

                if (!isSmall)
                {
                    Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 0.5, $"{kind.Name}在預設視窗不應需要左右捲動");
                }
            }
        }
    }

    /// <summary>由憑證產生的說明很長，不可把右邊的金額擠出畫面。</summary>
    [AvaloniaTheory]
    [InlineData(ReportKind.GeneralLedger)]
    [InlineData(ReportKind.Journal)]
    public async Task 很長的說明會換行而不是把金額擠出畫面(ReportKind kind)
    {
        var window = await OpenReportsAsync();
        var description = "電子發票或三聯式收銀機發票 AB12345678 " + string.Concat(Enumerable.Repeat("官方網站改版與後續維護，", 9));
        Record(OpenWorkspace(), new DateOnly(2026, 1, 20), "6113", 1_234_567.89m, description);
        var reports = Page<ReportsViewModel>(window);
        reports.SelectedKind = ReportsViewModel.Kinds.Single(option => option.Kind == kind);
        Settle(window);
        var scroll = Find<ScrollViewer>(window, "ReportScroll");
        Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 0.5, $"寬 {scroll.Extent.Width}，只看得到 {scroll.Viewport.Width}");
        Assert.True(Text().Bounds.Height > 30, "說明沒有換行");
        Snapshot(window, $"報表-{kind}-長說明");

        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Settle(window);
        Assert.Equal(Math.Max(reports.Table!.MinWidth, scroll.Viewport.Width), scroll.Extent.Width, 1.0);
        Snapshot(window, $"報表-{kind}-長說明-最小");

        TextBlock Text() => scroll.GetVisualDescendants().OfType<TextBlock>().First(text => text.Text == description);
    }

    [AvaloniaFact]
    public async Task 分錄很多時只建立看得到的列()
    {
        var window = await OpenReportsAsync();
        var workspace = OpenWorkspace();
        for (var i = 0; i < 300; i++)
        {
            Record(workspace, new DateOnly(2026, 3, 5), "6113", 100, $"第 {i} 筆");
        }

        var reports = Page<ReportsViewModel>(window);
        reports.SelectedKind = ReportsViewModel.Kinds.Single(option => option.Kind == ReportKind.Journal);
        Settle(window);

        Assert.True(reports.Table!.Lines.Count > 900);
        Assert.InRange(window.GetVisualDescendants().OfType<ReportRowView>().Count(), 5, 100);
    }

    // 待辦頁的概況

    [AvaloniaFact]
    public async Task 待辦頁的概況可以點到明細()
    {
        var window = await OpenReportsAsync();
        var shell = Shell(window);
        var home = shell.Pages.OfType<HomeViewModel>().Single();
        shell.SelectedPage = home;
        Settle(window);
        Assert.Equal(["收入|20,000", "支出|3,000", "預估應繳營業稅|950", "銀行餘額|117,950"], home.Summary.Select(tile => $"{tile.Name}|{tile.Amount}"));
        Snapshot(window, "待辦-概況");

        ClickTile(3);
        var reports = Page<ReportsViewModel>(window);
        Assert.Equal((ReportKind.GeneralLedger, "1113 銀行存款", "2026-03"), (reports.SelectedKind!.Kind, reports.SelectedAccount!.Name, reports.From));
        Assert.Equal(117_950m, reports.Report!.Rows[^1].Cells[^1].Amount);

        shell.SelectedPage = home;
        Settle(window);
        ClickTile(0);
        Assert.Equal((ReportKind.IncomeStatement, "2026-03", "2026-04"), (reports.SelectedKind!.Kind, reports.From, reports.To));

        shell.SelectedPage = home;
        Settle(window);
        ClickTile(2);
        Assert.Equal("2026-04", Page<VatReturnViewModel>(window).SelectedPeriod!.Code);

        void ClickTile(int index) => Click(window, window.GetVisualDescendants().OfType<Button>().Where(button => button.Name == "SummaryButton").ElementAt(index));
    }

    /// <summary>概況不可把逾期的警示擠到看不見的地方。</summary>
    [AvaloniaFact]
    public async Task 最小視窗不捲動就看得到逾期警示()
    {
        var window = await OpenAsync(capital: 1_234_567_890.12m, startOnHome: true, isTestData: false);
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Settle(window);
        Snapshot(window, "待辦-逾期-最小");

        AssertFits(window, "待辦");
        var alert = Find<Border>(window, "TaskAlertBox");
        Assert.True(alert.TranslatePoint(new Point(0, alert.Bounds.Height), window)!.Value.Y <= window.Height, "看不到逾期警示");
        Assert.Contains("1,234,567,890.12", Find<ItemsControl>(window, "SummaryTiles").GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text));
    }

    /// <summary>資本額 100,000、1 月租金、3 月有附憑證的收入與支出。</summary>
    private async Task<MainWindow> OpenReportsAsync(decimal capital = 100_000)
    {
        var window = await OpenAsync(capital: capital);
        var workspace = OpenWorkspace();
        workspace.Company.Update(workspace.Company.Find()! with { BusinessTaxId = Documents.Company });
        Record(workspace, new DateOnly(2026, 3, 2), "6112", 2_000, "房租");
        SaveDocument("35", "AB12345678", 20_000, 1_000, "4121", "官網改版");
        SaveDocument("25", "CD12345678", 1_000, 50, "6113", "印表機墨水");
        var shell = Shell(window);
        shell.SelectedPage = shell.Pages.OfType<ReportsViewModel>().Single();
        Settle(window);
        return window;

        void SaveDocument(string type, string number, decimal amount, decimal tax, string account, string description)
        {
            var (id, _) = workspace.Documents.Save(null, new DocumentInput
            {
                Type = type, Number = number, IssuedOn = new DateOnly(2026, 3, 10), Amount = amount, Tax = tax, CounterpartTaxId = Documents.Other,
                AccountId = Id(workspace, account), SettlementAccountId = Id(workspace, "1113"), Description = description,
            });
            Assert.Equal(1, workspace.Documents.PostDrafts([id]));
        }
    }

    private static void Record(Workspace workspace, DateOnly date, string account, decimal amount, string description) => workspace.Vouchers.Post(
        workspace.Vouchers.SaveDraft(null, new VoucherInput(
            EntryMode.General, date, description, [new(Id(workspace, account), amount, 0), new(Id(workspace, "1113"), 0, amount)])));

    private static string Id(Workspace workspace, string code) => workspace.Accounts.List().Single(account => account.Code == code).Id;

    /// <summary>點選報表中包含這段文字的一列。</summary>
    private static void Tap(Window window, string text)
    {
        var row = Find<ListBox>(window, "ReportList").GetVisualDescendants().OfType<TextBlock>().First(block => block.Text!.Contains(text, StringComparison.Ordinal) && ((ReportLine)block.DataContext!).Row.Link is not null);
        var point = row.TranslatePoint(new Point(5, 5), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Settle(window);
    }
}
