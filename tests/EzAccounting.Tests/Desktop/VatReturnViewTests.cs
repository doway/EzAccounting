using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Desktop;
using EzAccounting.Tests.Tax;

namespace EzAccounting.Tests.Desktop;

/// <summary>營業稅頁的操作。公司和官方測試檔相同，今天固定為 2026-11-05。</summary>
public sealed class VatReturnViewTests() : WindowTest("2026-11-05 09:00")
{
    private static readonly CompanyProfile Company = new("測試有限公司", new DateOnly(2026, 9, 1), Documents.Company, "420127777", "負責人");

    private static readonly CompanyProfile Complete = Company with { Filer = new TaxFiler("H", "測試", "02", "12345678") };

    private string Output => Path.Combine(DataDirectory, "輸出");

    [AvaloniaFact]
    public async Task 從補齊申報資料到標示已申報再取消()
    {
        var window = await OpenAsync(company: Company);
        ImportCase("case1_ok");
        var page = Show<VatReturnViewModel>(window);
        Assert.Equal("2026-10", page.SelectedPeriod!.Code);
        Assert.Equal("應繳 13,100 元", Find<TextBlock>(window, "VatResult").Text);
        Assert.Contains("縣市、電話區碼、電話", Find<SelectableTextBlock>(window, "VatProblems").Text);
        Assert.DoesNotContain(VisibleButtons(window), name => name is "GenerateButton" or "MarkFiledButton" or "ExportButton");

        var company = Show<CompanyViewModel>(window);
        company.Form.County = CompanyForm.Counties.Single(county => county.Name == "桃園市");
        Type(window, "FilerNameBox", "測試");
        Type(window, "PhoneAreaBox", "02");
        Type(window, "PhoneBox", "1234-5678");
        Click(window, "SaveCompanyButton");

        Show<VatReturnViewModel>(window);
        Assert.Contains("GenerateButton", VisibleButtons(window));
        page.Generate(Output);
        Settle(window);
        Assert.Contains("11510", Find<SelectableTextBlock>(window, "NoticeText").Text);
        Assert.Equal(ReturnFileTests.Read("case1_ok", ".TET_U"), File.ReadAllBytes(Path.Combine(Output, "11510", Documents.Company + ".TET_U")));

        Click(window, "MarkFiledButton");
        Assert.Contains("鎖住這一期的憑證", page.Pending!.Message);
        Click(window, "ConfirmButton");
        Assert.Equal("已申報（2026-11-05），結轉傳票 2026-0008", Find<TextBlock>(window, "VatStatus").Text);
        Assert.Equal("已申報", page.Periods.Single(period => period.Code == "2026-10").StatusName);
        Assert.DoesNotContain(VisibleButtons(window), name => name is "GenerateButton" or "MarkFiledButton");

        // 已申報的憑證只能改名稱與說明
        var documents = Show<DocumentsViewModel>(window);
        documents.Selected = documents.Items.First(row => row.Item.Number == "EK20000001");
        Settle(window);
        Assert.True(Find<TextBlock>(window, "FiledText").IsVisible);
        Assert.DoesNotContain(VisibleButtons(window), name => name is "ReopenButton" or "RemoveDocumentButton");
        Click(window, "EditDocumentButton");
        Assert.Empty(documents.Editor!.PeriodChoices);
        Type(window, "CounterpartNameBox", "新名稱");
        Click(window, "SaveDocumentButton");
        Assert.Equal("新名稱", documents.Selected!.Heading);
        Assert.Equal("2026-10", documents.Detail!.Input.FilingPeriod);

        Show<VatReturnViewModel>(window);
        page.SelectedPeriod = page.Periods.Single(period => period.Code == "2026-10");
        Settle(window);
        Click(window, "CancelFilingButton");
        Assert.Contains("不會撤回已經送出的申報", page.Pending!.Message);
        Click(window, "ConfirmButton");
        Assert.Contains("申報紀錄已取消", Find<TextBlock>(window, "VatStatus").Text);
        Assert.Contains("GenerateButton", VisibleButtons(window));
    }

    [AvaloniaFact]
    public async Task 按一列可以看來源憑證()
    {
        var window = await OpenAsync(company: Complete);
        ImportCase("case5_foreign");
        var page = Show<VatReturnViewModel>(window);

        ClickRow(window, "合計");

        Assert.Equal("合計", page.Sources!.Title);
        Assert.Equal(4, page.Sources.Items.Count);
        Assert.Equal("申報書：金額 100,286、稅額 5,014", Find<TextBlock>(window, "SourcesTotal").Text);
        Assert.True(page.Sources.HasInclusive);
        Assert.False(page.IsReturnVisible);

        Click(window, "HideSourcesButton");
        Assert.True(page.IsReturnVisible);
        ClickRow(window, "本期應實繳稅額"); // 不是由憑證直接組成
        Assert.Null(page.Sources);
    }

    [AvaloniaFact]
    public async Task 第一次申報可以填上期留抵()
    {
        var window = await OpenAsync(company: Complete);
        ImportCase("case3_carry");
        var page = Show<VatReturnViewModel>(window);

        Type(window, "CarriedForwardBox", "1,000");
        Assert.Equal("不用繳稅，留抵 2,000 元到下一期", Find<TextBlock>(window, "VatResult").Text);
        Assert.Contains("帳上的留抵稅額是 0 元，和上期留抵 1,000 元不同", Find<SelectableTextBlock>(window, "VatWarnings").Text);
        page.Generate(Output);
        Assert.Equal(ReturnFileTests.Read("case3_carry", ".TET_U"), File.ReadAllBytes(Path.Combine(Output, "11510", Documents.Company + ".TET_U")));

        // 重新開啟頁面後仍是產生時填的金額
        Show<CompanyViewModel>(window);
        Show<VatReturnViewModel>(window);
        Assert.Equal("1,000", Find<TextBox>(window, "CarriedForwardBox").Text);

        Type(window, "CarriedForwardBox", "一千");
        page.Generate(Output);
        Assert.Contains("上期留抵稅額必須是數字", page.Error);
        Type(window, "CarriedForwardBox", "-1");
        Assert.Contains("0 以上的整數", Find<SelectableTextBlock>(window, "VatProblems").Text);
    }

    /// <summary>用很大的金額檢查最小視窗下不會截斷數字。</summary>
    [AvaloniaFact]
    public async Task 最小視窗也能完整顯示()
    {
        var window = await OpenAsync(company: Company);
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        ImportCase("case1_ok");
        var workspace = OpenWorkspace();
        Add(workspace, "35", "AB00000001", 876_543_210, "4121");
        Add(workspace, "25", "AB00000002", 1_987_654_320, "1431", asset: true);
        var page = Show<VatReturnViewModel>(window);
        AssertFits(window, "缺少資料");
        Snapshot(window, "營業稅 缺少資料");

        workspace.Company.Update(workspace.Company.Find()! with { County = "H", PhoneArea = "02", Phone = "12345678" });
        page.Generate(Output);
        Settle(window);
        Assert.True(page.HasRefund);
        AssertFits(window, "已產生");
        Snapshot(window, "營業稅 已產生");
        Click(window, "MarkFiledButton");
        AssertFits(window, "確認");
        Snapshot(window, "營業稅 確認");
        Click(window, "ConfirmButton");
        var scroll = Find<ScrollViewer>(window, "VatScroll");
        foreach (var (offset, name) in new[] { (0.0, "已申報"), (0.5, "已申報 中段"), (1.0, "已申報 下段") })
        {
            scroll.Offset = new Avalonia.Vector(0, offset * (scroll.Extent.Height - scroll.Viewport.Height));
            Settle(window);
            AssertFits(window, name);
            Snapshot(window, $"營業稅 {name}");
        }

        ClickRow(window, "合計");
        AssertFits(window, "來源");
        Snapshot(window, "營業稅 來源");

        Show<CompanyViewModel>(window);
        AssertFits(window, "公司");
        Find<TextBox>(window, "PhoneBox").BringIntoView();
        Settle(window);
        Snapshot(window, "公司 申報人");

        window.RequestedThemeVariant = ThemeVariant.Dark;
        Show<VatReturnViewModel>(window);
        Snapshot(window, "營業稅 深色");
    }

    private void ImportCase(string name)
    {
        var workspace = OpenWorkspace();
        workspace.Documents.Import(workspace.Documents.PreviewImport(MediaFileTests.CasePath(name)));
        foreach (var item in workspace.Documents.List().Where(item => item.StatusName == "待分類"))
        {
            var input = workspace.Documents.Get(item.Id).Input;
            workspace.Documents.Save(item.Id, input with
            {
                AccountId = AccountId(workspace, input.Type[0] == '3' ? "4121" : "6113"), SettlementAccountId = AccountId(workspace, "1113"),
            });
        }

        workspace.Documents.PostDrafts(workspace.Documents.List().Select(item => item.Id));
    }

    private static void Add(Workspace workspace, string type, string number, decimal amount, string account, bool asset = false)
    {
        var input = new DocumentInput
        {
            Type = type, Number = number, IssuedOn = new DateOnly(2026, 9, 9), Amount = amount, CounterpartTaxId = Documents.Other, IsFixedAsset = asset,
            CounterpartName = "名稱很長的往來廠商股份有限公司台灣分公司", Description = "說明很長的固定資產：十六吋筆記型電腦與外接螢幕",
            AccountId = AccountId(workspace, account), SettlementAccountId = AccountId(workspace, "1113"),
        };
        workspace.Documents.PostDrafts([workspace.Documents.Save(null, input with { Tax = workspace.Documents.SuggestTax(input) }).Id]);
    }

    private static string AccountId(Workspace workspace, string code) => workspace.Accounts.List().Single(account => account.Code == code).Id;

    private static T Show<T>(MainWindow window)
        where T : PageViewModel
    {
        var shell = Shell(window);
        shell.SelectedPage = shell.Pages.OfType<T>().Single();
        Settle(window);
        return Page<T>(window);
    }

    private static void ClickRow(MainWindow window, string name)
    {
        var display = Page<VatReturnViewModel>(window).Sections.SelectMany(section => section.Rows).First(row => row.Row.Name == name);
        var button = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Button>()
            .First(button => button.CommandParameter is VatRowDisplay row && row.Row.Name == name);
        Assert.Equal(display.CanOpen, button.IsHitTestVisible);
        Click(window, button);
    }

    private static List<string?> VisibleButtons(MainWindow window) =>
        [.. Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => button.Name)];
}
