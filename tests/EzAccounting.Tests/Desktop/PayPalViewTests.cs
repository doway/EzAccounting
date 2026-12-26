using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Desktop;
using EzAccounting.Tests.Application;
using static EzAccounting.Tests.Application.PayPalSample;

namespace EzAccounting.Tests.Desktop;

/// <summary>PayPal 頁的操作。今天固定為 2026-11-05，帳務從 2026-09-01 開始。</summary>
public sealed class PayPalViewTests() : WindowTest("2026-11-05 09:00")
{
    private static readonly CompanyProfile Company = new("測試有限公司", new DateOnly(2026, 9, 1));

    [AvaloniaFact]
    public async Task 從匯入到入帳再取消()
    {
        var (window, page) = await OpenPayPalAsync();
        Assert.Contains("Activity download", Find<TextBlock>(window, "PayPalSummaryText").Text);
        page.PreviewImport(FilePath);
        Settle(window);
        Assert.Equal("新增 6 筆\n不匯入 2 筆（還沒完成或不影響餘額）", Find<SelectableTextBlock>(window, "PayPalImportSummary").Text);
        Fits(window, "PayPal 匯入");
        Click(window, "ConfirmPayPalImportButton");
        Assert.Equal((5, 2), (page.Items.Count, page.Balances.Count));
        Assert.Equal("和 PayPal 一致", page.Balances[0].Result);
        Fits(window, "PayPal 餘額");

        // 收款還沒有憑證：帶入新憑證，存檔過帳後回來對應
        page.Selected = page.Items[^1];
        Settle(window);
        Assert.Contains("找不到", Find<SelectableTextBlock>(window, "PayPalNotes").Text);
        Assert.Null(page.Entry);
        Fits(window, "PayPal 收款沒有憑證");
        Click(window, "CreateDocumentButton");
        var documents = Page<DocumentsViewModel>(window);
        Assert.Equal(("1,000", "USD", "Example Studio, Inc."), (documents.Editor!.ForeignAmount, documents.Editor.Currency.Code, documents.Editor.CounterpartName));
        Type(window, "NumberBox", "AB12345678");
        Type(window, "ExchangeRateBox", "31.5");
        Type(window, "RateSourceBox", "某銀行 2026-09-10 即期買入");
        Assert.Equal("新臺幣總額 31,500 元", Find<TextBlock>(window, "ForeignResultText").Text);
        Assert.Equal(["31,500", "1,500", "30,000"], documents.Editor.Preview.Select(line => line.Debit + line.Credit));
        Fits(window, "憑證 外幣");
        Click(window, "SaveDocumentButton");
        Click(window, "PostDocumentButton");
        Assert.Contains(documents.Detail!.Fields, field => field.Name == "外幣");

        Shell(window).SelectedPage = page;
        Settle(window);
        Assert.Single(page.Entry!.Documents);
        Type(window, "PayPalRateBox", "31");
        Type(window, "PayPalRateSourceBox", "某銀行 2026-09-10 即期買入");
        Assert.Contains("兌換損失 500 元", Find<SelectableTextBlock>(window, "PayPalPreviewText").Text);
        Assert.Equal(4, page.Entry.Preview.Count);
        Fits(window, "PayPal 收款");
        Click(window, "PostPayPalButton");

        // 接著選到下一筆較新的交易
        Assert.Contains("已過帳", Find<SelectableTextBlock>(window, "NoticeText").Text);
        Assert.Equal((4, "Conversion"), (page.Items.Count, page.Detail!.Item.Kind));
        Fits(window, "PayPal 換匯");

        page.SelectedFilter = PayPalViewModel.Filters[1];
        page.Selected = page.Items.Single(row => row.Item.IsPosted);
        Settle(window);
        Fits(window, "PayPal 已入帳");
        Click(window, "OpenPayPalVoucherButton");
        Assert.Equal("PayPal", Page<VouchersViewModel>(window).Detail!.KindName);

        // 傳票頁與憑證頁都只說明要回到 PayPal 頁取消，不提供沖銷
        Assert.False(Find<Button>(window, "ReverseButton", mustBeVisible: false).IsEffectivelyVisible);
        Assert.Contains("取消入帳", Find<TextBlock>(window, "PayPalVoucherText").Text);
        Shell(window).SelectedPage = documents;
        Settle(window);
        Assert.False(documents.CanReopen);
        Assert.Contains("取消入帳", Find<TextBlock>(window, "PaidText").Text);
        Click(window, "EditDocumentButton");
        Assert.Contains("先到「PayPal」頁", Find<TextBlock>(window, "LockedText").Text);
        Click(window, "CancelDocumentButton");
        Shell(window).SelectedPage = page;
        Settle(window);
        Click(window, "UndoPayPalButton");
        Click(window, "ConfirmButton");
        Assert.True(page.Detail!.Item.IsPending);
        Assert.Contains("已沖銷", Find<SelectableTextBlock>(window, "NoticeText").Text);
        documents.Refresh();
        Assert.True(documents.CanReopen);
    }

    [AvaloniaFact]
    public async Task 只是瀏覽不會改變分類()
    {
        var (window, page) = await OpenPayPalAsync();
        page.PreviewImport(FilePath);
        page.ConfirmImportCommand.Execute(null);
        page.SelectedFilter = PayPalViewModel.Filters[1];
        Settle(window);
        var before = OpenWorkspace().PayPal.List().Select(item => (item.Id, item.Kind)).ToList();
        Assert.True(before.Select(item => item.Kind).Distinct().Count() >= 5);

        foreach (var row in page.Items.Concat(page.Items.Reverse()).ToList())
        {
            page.Selected = row;
            Settle(window);
            Assert.Equal(row.Item.Kind, page.SelectedKind?.Code ?? row.Item.Kind);
            Assert.Equal(page.SelectedKind, Find<ComboBox>(window, "PayPalKindBox", mustBeVisible: false).SelectedItem);

            // 對應的內容也不可沿用上一筆
            if (page.Entry is { } entry)
            {
                var suggestion = page.Detail!.Suggestion;
                Assert.Equal((suggestion.DocumentId, suggestion.PairId, suggestion.AccountId), (entry.Document?.Id ?? "", entry.Pair?.Id ?? "", entry.Account?.Id ?? ""));
                Assert.Equal(entry.Pair, Find<ComboBox>(window, "PayPalPairBox", mustBeVisible: false).SelectedItem);
                Assert.Equal(entry.Account, Find<ComboBox>(window, "PayPalAccountBox", mustBeVisible: false).SelectedItem);
            }
        }

        Assert.Equal(before, OpenWorkspace().PayPal.List().Select(item => (item.Id, item.Kind)));
    }

    [AvaloniaFact]
    public async Task 去其他頁再回來時保留已輸入的匯率()
    {
        var (window, page) = await OpenPayPalAsync(Row("T1", "09/20/2026", "-10.00"));
        page.Selected = page.Items[0];
        Settle(window);
        Type(window, "PayPalTwdBox", "310");
        page.Entry!.Account = page.Entry.Accounts.Single(account => account.Code == "6135");

        Shell(window).SelectedPage = Shell(window).Pages.OfType<AccountsViewModel>().Single();
        Shell(window).SelectedPage = page;
        Settle(window);

        Assert.Equal(("310", "6135"), (page.Entry!.TwdAmount, page.Entry.Account!.Code));
        Assert.Contains("不夠支出", page.Entry.PreviewText);
    }

    [AvaloniaFact]
    public async Task 不明的日期順序時區與類型由使用者選擇()
    {
        var (window, page) = await OpenPayPalAsync();
        var path = Path.Combine(DataDirectory, "明細.csv");
        File.WriteAllBytes(path, Build(Row("T1", "10/05/2026", "10.00", ("TimeZone", "CST"), ("Type", "Something New"))));
        page.PreviewImport(path);
        Settle(window);
        Assert.False(Find<Button>(window, "ConfirmPayPalImportButton").IsEnabled);
        Fits(window, "PayPal 匯入 選擇格式");

        // 檔案在選擇格式之前被移走
        File.Move(path, path + ".bak");
        page.Import!.DateOrder = PayPalImportViewModel.DateOrders[1];
        Settle(window);
        Assert.NotEqual("", Find<SelectableTextBlock>(window, "PayPalImportError").Text);
        Assert.False(page.Import.CanImport);
        File.Move(path + ".bak", path);

        page.Import.DateOrder = PayPalImportViewModel.DateOrders[0];
        page.Import.TimeZone = PayPalImportViewModel.TimeZones[0];
        Settle(window);
        Click(window, "ConfirmPayPalImportButton");
        page.Selected = Assert.Single(page.Items);
        Settle(window);
        Assert.Equal((null, null), (page.Entry, page.SelectedKind));
        Fits(window, "PayPal 待分類");

        page.SelectedKind = page.Detail!.Kinds.Single(kind => kind.Name == "其他收支");
        Settle(window);
        Assert.Equal("Other", page.Detail!.Item.Kind);
        Assert.NotNull(page.Entry);
        Fits(window, "PayPal 其他收支");

        Click(window, "RemovePayPalImportButton");
        Click(window, "ConfirmButton");
        Assert.Empty(page.Balances);
    }

    [AvaloniaFact]
    public async Task 讀不懂的檔案顯示原因()
    {
        var (window, page) = await OpenPayPalAsync();
        var path = Path.Combine(DataDirectory, "其他.csv");
        File.WriteAllText(path, "a,b\r\n1,2\r\n");

        page.PreviewImport(path);
        Settle(window);

        Assert.Null(page.Import);
        Assert.Contains("切換成英文", Find<SelectableTextBlock>(window, "ErrorText").Text);
    }

    [AvaloniaFact]
    public async Task 憑證頁有沒存檔的內容時不帶入()
    {
        var (window, page) = await OpenPayPalAsync(Row("T1", "09/20/2026", "10.00"));
        var documents = Shell(window).Pages.OfType<DocumentsViewModel>().Single();
        documents.NewCommand.Execute(null);
        documents.Editor!.Number = "XY00000000";
        page.Selected = page.Items[0];
        Settle(window);

        Click(window, "CreateDocumentButton");

        Assert.Same(page, Shell(window).SelectedPage);
        Assert.Contains("沒存檔", Find<SelectableTextBlock>(window, "ErrorText").Text);
        Assert.Equal("XY00000000", documents.Editor.Number);
    }

    [AvaloniaFact]
    public async Task 新臺幣收款也能帶入新憑證()
    {
        var (window, page) = await OpenPayPalAsync(Row("T1", "09/20/2026", "1,050.00", ("Currency", "TWD")));
        page.Selected = page.Items[0];
        Settle(window);
        Click(window, "CreateDocumentButton");
        var documents = Page<DocumentsViewModel>(window);
        Assert.Equal(("1,050", "", false), (documents.Editor!.Amount, documents.Editor.Currency.Code, documents.Editor.HasForeign));
        Type(window, "NumberBox", "AB12345678");
        Click(window, "SaveDocumentButton");
        Click(window, "PostDocumentButton");

        Shell(window).SelectedPage = page;
        Settle(window);
        Assert.False(page.Entry!.HasRate);
        Click(window, "PostPayPalButton");
        Assert.Empty(page.Items);
        Assert.Equal(("1,050.00", "0.00"), (page.Balances[0].Book, page.Balances[0].Pending));
    }

    [AvaloniaFact]
    public async Task 還不能評價時先說明原因而不要求匯率()
    {
        Now = "2027-01-05 09:00";
        var (window, page) = await OpenPayPalAsync(Row("T1", "12/20/2026", "10.00"));
        PostForeign(OpenWorkspace(), "AB12345678", 100);
        page.Refresh();
        Settle(window);
        Click(window, "RevaluationButton");

        Assert.Contains("還有 1 筆 PayPal 交易沒有處理", Find<SelectableTextBlock>(window, "RevaluationProblem").Text);
        Assert.False(Find<ItemsControl>(window, "RevaluationRates", mustBeVisible: false).IsEffectivelyVisible);
        Assert.False(Find<Button>(window, "ConfirmRevaluationButton").IsEnabled);
    }

    [AvaloniaFact]
    public async Task 年底評價()
    {
        Now = "2027-01-05 09:00";
        var (window, page) = await OpenPayPalAsync();
        Assert.False(page.CanRevalue);
        var workspace = OpenWorkspace();
        PostForeign(workspace, "AB12345678", 100);
        PostForeign(workspace, "AB12345679", 1);
        page.Refresh();
        Settle(window);

        Click(window, "RevaluationButton");
        Assert.Equal(2, page.Revaluation!.Items.Count);
        Assert.False(Find<Button>(window, "ConfirmRevaluationButton").IsEnabled);
        Type(window, "RevaluationRateBox", "32");
        Type(window, "RevaluationSourceBox", "某銀行 2026-12-31");
        Assert.Equal("未實現兌換利益 101 元", Find<SelectableTextBlock>(window, "RevaluationText").Text);
        page.Revaluation.Items[1].IsIncluded = false;
        Settle(window);
        Assert.Equal("未實現兌換利益 100 元", Find<SelectableTextBlock>(window, "RevaluationText").Text);
        Fits(window, "PayPal 年底評價");
        Click(window, "ConfirmRevaluationButton");

        Assert.Null(page.Revaluation);
        Assert.Contains("已記錄 2026 年底評價", Find<SelectableTextBlock>(window, "NoticeText").Text);
        var reports = Shell(window).Pages.OfType<ReportsViewModel>().Single();
        reports.ShowReport(new ReportRequest(ReportKind.ExchangeGainLoss, "2026-09", "2026-12"));
        Shell(window).SelectedPage = reports;
        Settle(window);
        Assert.Equal("100", reports.Report!.Rows[^1].Cells[^1].Text);
    }

    [AvaloniaFact]
    public async Task 兌換損益計算表在畫面與PDF都放得下()
    {
        var (window, _) = await OpenPayPalAsync();
        var workspace = OpenWorkspace();
        var service = workspace.PayPal;
        string AccountId(string code) => workspace.Accounts.List().Single(account => account.Code == code).Id;
        string Next(string kind) => service.List(pendingOnly: true).Last(item => item.Kind == kind).Id;
        service.Import(service.PreviewImport(FilePath));
        var document = workspace.Documents.Save(null, service.PrefillDocument(Next("Receipt")) with { Number = "AB12345678", ExchangeRate = 31.5m, RateSource = "某銀行" }).Id;
        workspace.Documents.PostDrafts([document]);
        service.Post(Next("Receipt"), new PayPalEntry { DocumentId = document, Rate = 31, RateSource = "某銀行 2026-09-10 即期買入" });
        service.Post(Next("Conversion"), service.Get(Next("Conversion")).Suggestion with { Rate = 35, RateSource = "某銀行" });
        service.Post(Next("Other"), new PayPalEntry { AccountId = AccountId("6135"), Rate = 31, RateSource = "某銀行" });
        service.Post(Next("Withdrawal"), service.Get(Next("Withdrawal")).Suggestion with { TwdAmount = 15_600 });

        var reports = Shell(window).Pages.OfType<ReportsViewModel>().Single();
        reports.ShowReport(new ReportRequest(ReportKind.ExchangeGainLoss, "2026-09", "2026-11"));
        Shell(window).SelectedPage = reports;
        Settle(window);
        Snapshot(window, "報表 兌換損益計算表");
        var scroll = Find<ScrollViewer>(window, "ReportScroll");
        Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 0.5, "預設視窗不應需要左右捲動");
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Settle(window);
        Snapshot(window, "報表 兌換損益計算表 最小");
        Assert.All(scroll.GetVisualDescendants().OfType<ReportRowView>().SelectMany(row => row.Children.OfType<TextBlock>()), text =>
        {
            Assert.True(text.DesiredSize.Width <= text.Bounds.Width + text.Margin.Left + text.Margin.Right + 0.5, $"{text.Text} 被截斷");
            Assert.True(text.TranslatePoint(new Point(text.Bounds.Width, 0), scroll)!.Value.X <= scroll.Extent.Width + 0.5, $"{text.Text} 超出範圍");
        });

        var pdf = ReportPdf.Write(reports.Report!);
        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
        if (Environment.GetEnvironmentVariable("EZACCOUNTING_SNAPSHOT_DIR") is { Length: > 0 } directory)
        {
            File.WriteAllBytes(Path.Combine(directory, "兌換損益計算表.pdf"), pdf);
        }
    }

    private async Task<(MainWindow Window, PayPalViewModel Page)> OpenPayPalAsync(params Dictionary<string, string>[] rows)
    {
        var window = await OpenAsync(company: Company);
        if (rows.Length > 0)
        {
            var path = Path.Combine(DataDirectory, "測試.csv");
            File.WriteAllBytes(path, Build(rows));
            var service = OpenWorkspace().PayPal;
            service.Import(service.PreviewImport(path));
        }

        var page = Shell(window).Pages.OfType<PayPalViewModel>().Single();
        Shell(window).SelectedPage = page;
        Settle(window);
        return (window, page);
    }

    /// <summary>開立一張還沒收款的外幣發票。</summary>
    private static void PostForeign(Workspace workspace, string number, decimal amount)
    {
        string AccountId(string code) => workspace.Accounts.List().Single(account => account.Code == code).Id;
        workspace.Documents.PostDrafts([workspace.Documents.Save(null, new DocumentInput
        {
            Type = "35", Number = number, IssuedOn = new DateOnly(2026, 12, 10), Currency = "USD", ForeignAmount = amount, ExchangeRate = 31, RateSource = "某銀行",
            CounterpartName = "Example Studio", AccountId = AccountId("4121"), SettlementAccountId = AccountId("1191"),
        }).Id]);
    }

    /// <summary>縮到最小與預設大小時都不會截斷。</summary>
    private static void Fits(MainWindow window, string name)
    {
        var size = new Size(window.Width, window.Height);
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Settle(window);
        AssertFits(window, name);
        Snapshot(window, $"{name} 最小");
        (window.Width, window.Height) = (size.Width, size.Height);
        Settle(window);
        AssertFits(window, name);
        Snapshot(window, name);
    }
}
