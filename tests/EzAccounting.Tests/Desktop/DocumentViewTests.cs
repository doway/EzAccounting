using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Desktop;
using EzAccounting.Tests.Tax;

namespace EzAccounting.Tests.Desktop;

/// <summary>憑證頁的操作。公司和官方測試檔相同，今天固定為 2026-11-05。</summary>
public sealed class DocumentViewTests() : WindowTest("2026-11-05 09:00")
{
    private static readonly CompanyProfile Company = new("測試有限公司", new DateOnly(2026, 9, 1), Documents.Company, "420127777");

    [AvaloniaFact]
    public async Task 輸入進項發票附上檔案並從傳票開啟()
    {
        var window = await OpenDocumentsAsync();
        var page = Page<DocumentsViewModel>(window);
        Click(window, "NewDocumentButton");
        Click(window, "SaveDocumentButton");
        Assert.Contains("發票號碼", Find<SelectableTextBlock>(window, "ErrorText").Text);

        Type(window, "NumberBox", "AB12345678");
        Type(window, "CounterpartTaxIdBox", Documents.Other);
        Type(window, "DocumentAmountBox", "1,000");
        Assert.Equal("50", Find<TextBox>(window, "TaxBox").Text);
        Choose(window, "PurposeBox", "6113 文具用品");
        Choose(window, "SettlementBox", "1113 銀行存款");
        Assert.Equal(
            [new LineDisplay("6113 文具用品", "1,000", "", ""), new LineDisplay("1268 進項稅額", "50", "", ""), new LineDisplay("1113 銀行存款", "", "1,050", "")],
            page.Editor!.Preview);
        Click(window, "SaveDocumentButton");

        Assert.Equal("草稿", Find<TextBlock>(window, "DocumentStatus").Text);
        Assert.Contains("紙本憑證仍要保存", Find<TextBlock>(window, "PaperNotice").Text);
        var file = Path.Combine(DataDirectory, "發票.pdf");
        File.WriteAllText(file, "內容");
        page.Attachments!.Add([file, MediaFileTests.CasePath("case1_ok")]);
        Settle(window);
        Assert.Contains("只能附加", Find<SelectableTextBlock>(window, "AttachmentError").Text);
        Click(window, "PostDocumentButton");
        Assert.Equal("傳票 2026-0001", Find<TextBlock>(window, "DocumentVoucher").Text);

        var vouchers = Show<VouchersViewModel>(window);
        vouchers.Selected = Assert.Single(vouchers.Items);
        Settle(window);
        Assert.True(Find<StackPanel>(window, "DocumentLink").IsVisible);
        var attachment = Assert.Single(vouchers.Attachments!.Items);
        Assert.Equal("內容", File.ReadAllText(vouchers.Attachments.FindFile(attachment)!));
        Assert.False(vouchers.Attachments.CanChange);
    }

    [AvaloniaFact]
    public async Task 匯入前先預覽而且第二次沒有可以匯入的資料()
    {
        var window = await OpenDocumentsAsync();
        var page = Page<DocumentsViewModel>(window);
        page.PreviewImport(MediaFileTests.CasePath("case1_ok"));
        Settle(window);
        Assert.Empty(page.Items);
        Assert.False(page.NewCommand.CanExecute(null));
        Assert.Equal([new ImportTotalRow("銷項", "4", "352,100", "17,500"), new("銷項折讓", "1", "10,000", "500"), new("進項", "3", "83,000", "4,150")], page.Import!.Totals);
        Click(window, "ConfirmImportButton");

        Assert.Equal(8, page.Items.Count);
        Assert.Contains("待分類", Find<SelectableTextBlock>(window, "NoticeText").Text);

        page.PreviewImport(MediaFileTests.CasePath("case1_ok"));
        Settle(window);
        Assert.Contains("已存在 8 筆", Find<SelectableTextBlock>(window, "ImportSummary").Text);
        Assert.False(Find<Button>(window, "ConfirmImportButton").IsEffectivelyEnabled);
        Click(window, "CancelImportButton");
        Assert.Equal(8, page.Items.Count);

        page.PreviewImport(Path.Combine(DataDirectory, "沒有.TXT"));
        Settle(window);
        Assert.Contains("無法讀取", Find<SelectableTextBlock>(window, "ErrorText").Text);
        Assert.True(page.IsIdle);
    }

    [AvaloniaFact]
    public async Task 分類一張後套用到同一對象並全部過帳()
    {
        var window = await OpenDocumentsAsync();
        var page = Page<DocumentsViewModel>(window);
        foreach (var number in new[] { "AB00000001", "AB00000002" })
        {
            Click(window, "NewDocumentButton");
            Type(window, "NumberBox", number);
            Type(window, "CounterpartTaxIdBox", Documents.Other);
            Type(window, "DocumentAmountBox", "1000");
            Click(window, "SaveDocumentButton");
        }

        Click(window, "EditDocumentButton");
        Choose(window, "PurposeBox", "6121 交際費");
        Choose(window, "SettlementBox", "1113 銀行存款");
        page.Editor!.NonDeductible = DocumentEditorViewModel.NonDeductibleChoices.Single(choice => choice.Code == "Entertainment");
        Click(window, "SaveDocumentButton");
        page.Selected = null;
        Settle(window);
        Click(window, "ClassifyAllButton");
        Assert.All(page.Items, row => Assert.Equal(("草稿", "不可扣抵：交際應酬"), (row.Item.StatusName, row.Item.Note)));

        Click(window, "PostAllButton");
        Click(window, "ConfirmButton");
        Assert.All(page.Items, row => Assert.Equal("已過帳", row.Item.StatusName));
        Assert.Contains("都已經入帳", Find<TextBlock>(window, "SummaryText").Text);

        // 新增同一對象時直接帶入
        Click(window, "NewDocumentButton");
        Type(window, "CounterpartTaxIdBox", Documents.Other);
        Assert.Equal(("6121", "1113", "Entertainment"), (page.Editor!.Purpose?.Code, page.Editor.Settlement?.Code, page.Editor.NonDeductible?.Code));
    }

    [AvaloniaFact]
    public async Task 已過帳的憑證先沖銷再更正()
    {
        var window = await OpenDocumentsAsync();
        var page = Page<DocumentsViewModel>(window);
        await AddPostedAsync(window);

        Click(window, "EditDocumentButton");
        Assert.True(Find<TextBlock>(window, "LockedText").IsVisible);
        Assert.False(Find<TextBox>(window, "DocumentAmountBox").IsEffectivelyEnabled);
        Assert.True(Find<TextBox>(window, "CounterpartNameBox").IsEffectivelyEnabled);
        Type(window, "CounterpartNameBox", "某公司");
        Click(window, "SaveDocumentButton");
        Assert.Equal("已過帳", Find<TextBlock>(window, "DocumentStatus").Text);

        Click(window, "ReopenButton");
        Click(window, "ConfirmButton");
        Assert.Equal(("1,000", "50"), (page.Editor!.Amount, page.Editor.Tax));
        Type(window, "DocumentAmountBox", "2000");
        Assert.Equal("100", page.Editor.Tax);
        Click(window, "SaveDocumentButton");
        Click(window, "PostDocumentButton");
        Assert.Equal("傳票 2026-0003", Find<TextBlock>(window, "DocumentVoucher").Text);
    }

    [AvaloniaFact]
    public async Task 移除登錄前先確認()
    {
        var window = await OpenDocumentsAsync();
        var page = Page<DocumentsViewModel>(window);
        Click(window, "NewDocumentButton");
        Type(window, "NumberBox", "AB00000001");
        Type(window, "CounterpartTaxIdBox", Documents.Other);
        Type(window, "DocumentAmountBox", "1000");
        Click(window, "SaveDocumentButton");

        Click(window, "RemoveDocumentButton");
        Assert.Equal("待分類", Assert.Single(page.Items).Item.StatusName);
        Click(window, "ConfirmButton");

        Assert.Equal("已移除", Assert.Single(page.Items).Item.StatusName);
        Assert.False(page.CanEdit);
        Assert.False(page.Attachments!.CanChange);
    }

    [AvaloniaFact]
    public async Task 依種類只顯示需要的欄位()
    {
        var window = await OpenDocumentsAsync();
        var page = Page<DocumentsViewModel>(window);
        Click(window, "NewDocumentButton");
        var editor = page.Editor!;
        string[] Visible() =>
        [
            .. new (string Name, bool IsVisible)[]
            {
                ("課稅別", editor.HasTreatment), ("稅額", editor.HasTaxBox), ("通關", editor.HasCustoms), ("扣抵", editor.HasDeduction),
                ("訖號", editor.HasRange), ("統編", editor.HasTaxId), ("期別", editor.HasPeriodChoice), ("金額", editor.HasAmount),
            }.Where(field => field.IsVisible).Select(field => field.Name),
        ];

        editor.Date = new DateTime(2026, 9, 1);
        Assert.Equal(["課稅別", "稅額", "扣抵", "統編", "期別", "金額"], Visible());
        Select("foreign_service");
        Assert.Equal(["統編", "金額"], Visible());
        Assert.Equal("金額（新臺幣）", editor.AmountLabel);
        Select("35");
        Assert.Equal(["課稅別", "訖號", "統編", "金額"], Visible());
        Assert.Equal("總額（含稅）", editor.AmountLabel);
        editor.CounterpartTaxId = Documents.Other;
        Assert.Equal(["課稅別", "稅額", "統編", "金額"], Visible());
        Assert.Equal("銷售額（未稅）", editor.AmountLabel);
        editor.Treatment = editor.TreatmentChoices.Single(choice => choice.Code == "ZeroRated");
        Assert.Equal(["課稅別", "通關", "統編", "金額"], Visible());
        editor.Treatment = editor.TreatmentChoices.Single(choice => choice.Code == "Unused");
        Assert.Equal(["課稅別", "訖號"], Visible());
        Select("33");
        Assert.Equal("Taxable", editor.Treatment!.Code);
        Assert.Equal("原發票號碼", editor.NumberLabel);
        Assert.Equal("4114", editor.PurposeChoices[0].Code);

        void Select(string code)
        {
            editor.SelectedType = DocumentEditorViewModel.Types.Single(type => type.Code == code);
            Settle(window);
            Assert.Same(editor.SelectedType, Find<ComboBox>(window, "TypeBox").SelectedItem);
            Assert.Same(editor.Treatment, editor.HasTreatment ? Find<ComboBox>(window, "TreatmentBox").SelectedItem : editor.Treatment);
        }
    }

    [AvaloniaFact]
    public async Task 手動輸入的稅額不會被覆蓋()
    {
        var window = await OpenDocumentsAsync();
        var page = Page<DocumentsViewModel>(window);
        Click(window, "NewDocumentButton");
        Type(window, "NumberBox", "AB00000001");
        Type(window, "CounterpartTaxIdBox", Documents.Other);
        Type(window, "DocumentAmountBox", "1010");
        Assert.Equal("51", page.Editor!.Tax);
        Type(window, "TaxBox", "50");
        Click(window, "SaveDocumentButton");
        Assert.Contains("5%", Find<SelectableTextBlock>(window, "DocumentWarnings").Text);

        Click(window, "EditDocumentButton");
        Assert.Equal("50", page.Editor!.Tax);
        Type(window, "CounterpartNameBox", "某公司");
        Assert.Equal("50", page.Editor.Tax);
    }

    [AvaloniaFact]
    public async Task 最小尺寸下憑證頁的每種畫面都在範圍內()
    {
        var window = await OpenDocumentsAsync();
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        var page = Page<DocumentsViewModel>(window);
        page.PreviewImport(MediaFileTests.CasePath("case1_ok"));
        Check("匯入預覽");
        page.ConfirmImportCommand.Execute(null);
        Check("匯入後");
        page.Selected = page.Items.First(row => row.Item.Number == "EM40000001");
        Check("憑證內容");
        foreach (var type in DocumentEditorViewModel.Types)
        {
            page.CancelEditCommand.Execute(null);
            page.NewCommand.Execute(null);
            page.Editor!.SelectedType = type;
            Check($"輸入 {type.Code}");
        }

        void Check(string name)
        {
            Settle(window);
            AssertFits(window, name);
            Snapshot(window, $"憑證 {name}");
        }
    }

    private async Task<MainWindow> OpenDocumentsAsync()
    {
        var window = await OpenAsync(company: Company);
        Show<DocumentsViewModel>(window);
        return window;
    }

    private static T Show<T>(MainWindow window)
        where T : PageViewModel
    {
        var shell = Shell(window);
        shell.SelectedPage = shell.Pages.OfType<T>().Single();
        Settle(window);
        return (T)shell.SelectedPage;
    }

    private static Task AddPostedAsync(MainWindow window)
    {
        Click(window, "NewDocumentButton");
        Type(window, "NumberBox", "AB00000001");
        Type(window, "CounterpartTaxIdBox", Documents.Other);
        Type(window, "DocumentAmountBox", "1000");
        Choose(window, "PurposeBox", "6113 文具用品");
        Choose(window, "SettlementBox", "1113 銀行存款");
        Click(window, "SaveDocumentButton");
        Click(window, "PostDocumentButton");
        return Task.CompletedTask;
    }
}
