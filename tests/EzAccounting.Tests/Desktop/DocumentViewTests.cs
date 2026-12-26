using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Desktop;
using EzAccounting.Tests.Tax;
using DocumentType = EzAccounting.Core.DocumentType;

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
        Assert.Contains("附件 1", page.Selected!.Status);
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
        AddPosted(window);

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

    /// <summary>報稅時輸入的多半是上一期的發票，期別沒有跟著日期改變就會漏報進項。</summary>
    [AvaloniaFact]
    public async Task 申報期別跟著憑證日期改變而且保留刻意延後的選擇()
    {
        var window = await OpenDocumentsAsync();
        var page = Page<DocumentsViewModel>(window);
        Click(window, "NewDocumentButton");
        Assert.Equal("2026-12", page.Editor!.FilingPeriod?.Code);
        page.Editor.Date = new DateTime(2026, 9, 20);
        Settle(window);
        Assert.Equal("2026-10", page.Editor.FilingPeriod?.Code);
        Type(window, "NumberBox", "AB00000001");
        Type(window, "CounterpartTaxIdBox", Documents.Other);
        Type(window, "DocumentAmountBox", "1000");
        Click(window, "SaveDocumentButton");
        Assert.Contains(new DetailField("申報期別", "2026 年 9–10 月"), page.Detail!.Fields);

        Click(window, "EditDocumentButton");
        page.Editor!.FilingPeriod = page.Editor.PeriodChoices.Single(choice => choice.Code == "2026-12");
        page.Editor.Date = new DateTime(2026, 9, 21);
        Settle(window);
        Assert.Equal("2026-12", page.Editor.FilingPeriod?.Code);
        Click(window, "SaveDocumentButton");
        Assert.Equal(("2026-12", new DateOnly(2026, 9, 21)), (page.Detail!.Input.FilingPeriod, page.Detail.Input.IssuedOn!.Value));

        // 換成銷項後只能在當期申報
        Click(window, "EditDocumentButton");
        page.Editor!.SelectedType = DocumentEditorViewModel.Types.Single(type => type.Code == "35");
        Settle(window);
        Assert.Equal("2026-10", page.Editor.FilingPeriod?.Code);
    }

    [AvaloniaTheory]
    [InlineData("case1_ok")]
    [InlineData("case2_bad")]
    [InlineData("case3_carry")]
    [InlineData("case5_foreign")]
    [InlineData("case6_map")]
    [InlineData("case7_mismatch")]
    [InlineData("case8_formats")]
    [InlineData("case11_ranges")]
    public async Task 開啟匯入的憑證後原樣儲存不會改變內容(string name)
    {
        var window = await OpenDocumentsAsync();
        var page = Page<DocumentsViewModel>(window);
        page.PreviewImport(MediaFileTests.CasePath(name));
        page.ConfirmImportCommand.Execute(null);
        Assert.NotEmpty(page.Items);
        AssertUnchangedAfterSaving(window);
    }

    [AvaloniaFact]
    public async Task 開啟每一種憑證後原樣儲存不會改變內容()
    {
        var window = await OpenDocumentsAsync();
        var page = Page<DocumentsViewModel>(window);
        var sequence = 10_000_000;
        var documents = OpenWorkspace().Documents;
        foreach (var type in DocumentService.Types)
        {
            var document = Documents.Of(DocumentType.FromCode(type.Code));
            var accounts = documents.Accounts(type.Code);
            documents.Save(null, new DocumentInput
            {
                Type = type.Code, Number = document.Number.StartsWith("AB", StringComparison.Ordinal) ? $"AB{sequence++}" : document.Number,
                IssuedOn = document.IssuedOn, CounterpartTaxId = document.CounterpartTaxId ?? "", CounterpartName = "某公司",
                Amount = document.Amount, Tax = document.Tax, Description = "說明",
                AccountId = accounts.Purposes[^1].Id, SettlementAccountId = accounts.Settlements[^1].Id,
            });
        }

        // 特別的內容：固定資產、不可扣抵、只填含稅總額、稅額有尾差、零稅率、免稅、作廢與連續發票
        var purchase = new DocumentInput { Type = "21", IssuedOn = new DateOnly(2026, 9, 15), CounterpartTaxId = Documents.Other, Amount = 1_000, Tax = 50 };
        var sale = new DocumentInput { Type = "35", IssuedOn = new DateOnly(2026, 9, 15), Amount = 1_000 };
        DocumentInput[] inputs =
        [
            purchase with { Number = "CD00000001", IsFixedAsset = true, FilingPeriod = "2026-12" },
            purchase with { Number = "CD00000002", NonDeductible = "Entertainment" },
            purchase with { Number = "CD00000003", Tax = 49 },
            purchase with { Number = "CD00000004", Treatment = "Exempt", Tax = 0 },
            purchase with { Type = "22", Number = "Z999", Tax = 0 },
            sale with { Number = "EF00000001", Treatment = "ZeroRated", Customs = DocumentService.CustomsChoices[^1].Code },
            sale with { Number = "EF00000002", Treatment = "Void", Amount = 0 },
            sale with { Number = "EF00000003", NumberEnd = "00000009" },
            sale with { Number = "EF00000010", NumberEnd = "00000050", Treatment = "Unused", Amount = 0 },
        ];
        foreach (var input in inputs)
        {
            documents.Save(null, input);
        }

        page.Refresh();
        AssertUnchangedAfterSaving(window);

        // 全部過帳後，開啟再儲存也不會被拒絕
        documents.PostDrafts(page.Items.Select(row => row.Item.Id));
        page.Refresh();
        Assert.Contains(page.Items, row => row.Item.StatusName == "已過帳");
        AssertUnchangedAfterSaving(window);
    }

    [AvaloniaFact]
    public async Task 科目停用後修改其他欄位不會遺失分類()
    {
        var window = await OpenDocumentsAsync();
        var page = Page<DocumentsViewModel>(window);
        AddPosted(window);
        Click(window, "NewDocumentButton");
        Type(window, "NumberBox", "AB00000002");
        Type(window, "CounterpartTaxIdBox", Documents.Other);
        Type(window, "DocumentAmountBox", "1000");
        Click(window, "SaveDocumentButton");
        Assert.Equal("草稿", page.Detail!.StatusName);
        var workspace = OpenWorkspace();
        var stationery = workspace.Accounts.List().Single(account => account.Code == "6113");
        workspace.Accounts.SetActive(stationery.Id, false);

        foreach (var row in page.Items.ToList())
        {
            page.Selected = page.Items.Single(item => item.Item.Id == row.Item.Id);
            var before = page.Detail!.Input;
            Assert.Equal(stationery.Id, before.AccountId);
            Click(window, "EditDocumentButton");
            Assert.Equal("6113 文具用品（已停用）", page.Editor!.Purpose?.Display);
            Type(window, "CounterpartNameBox", "新名稱");
            Click(window, "SaveDocumentButton");

            // 已過帳的可以只改名稱；草稿不能再用停用的科目，但要說明原因並保留輸入
            if (page.Editor is { } editor)
            {
                Assert.Contains("停用", page.Error);
                Assert.Equal(stationery.Id, editor.Purpose?.Id);
                Click(window, "CancelDocumentButton");
                Assert.Equal(before, page.Detail!.Input);
            }
            else
            {
                Assert.Equal(before with { CounterpartName = "新名稱" }, page.Detail!.Input);
            }
        }

        Assert.Contains(page.Items, row => row.Item.StatusName == "已過帳" && row.Heading == "新名稱");
    }

    [AvaloniaFact]
    public async Task 改變種類後不會留下看不到的欄位內容()
    {
        var window = await OpenDocumentsAsync();
        var page = Page<DocumentsViewModel>(window);
        Click(window, "NewDocumentButton");
        var editor = page.Editor!;
        editor.Date = new DateTime(2026, 9, 15);
        Type(window, "NumberBox", "AB00000001");
        Type(window, "CounterpartTaxIdBox", Documents.Other);
        Type(window, "DocumentAmountBox", "1000");
        editor.IsFixedAsset = true;
        editor.NonDeductible = DocumentEditorViewModel.NonDeductibleChoices.Single(choice => choice.Code == "Entertainment");
        editor.SelectedType = DocumentEditorViewModel.Types.Single(type => type.Code == "35");
        editor.Treatment = editor.TreatmentChoices.Single(choice => choice.Code == "ZeroRated");
        editor.Customs = DocumentEditorViewModel.CustomsChoices[^1];
        editor.Treatment = editor.TreatmentChoices.Single(choice => choice.Code == "Taxable");
        Click(window, "SaveDocumentButton");
        Assert.Equal(("", false, ""), (page.Detail!.Input.Customs, page.Detail.Input.IsFixedAsset, page.Detail.Input.NonDeductible));

        Click(window, "EditDocumentButton");
        page.Editor!.Amount = "不是數字";
        page.Editor.Treatment = page.Editor.TreatmentChoices.Single(choice => choice.Code == "Void");
        Click(window, "SaveDocumentButton");
        Assert.Null(page.Error);
        Assert.Equal(("作廢", 0m, 0m, ""), (page.Detail!.StatusName, page.Detail.Input.Amount, page.Detail.Input.Tax, page.Detail.Input.CounterpartTaxId));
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

    private static void AddPosted(MainWindow window)
    {
        Click(window, "NewDocumentButton");
        Type(window, "NumberBox", "AB00000001");
        Type(window, "CounterpartTaxIdBox", Documents.Other);
        Type(window, "DocumentAmountBox", "1000");
        Choose(window, "PurposeBox", "6113 文具用品");
        Choose(window, "SettlementBox", "1113 銀行存款");
        Click(window, "SaveDocumentButton");
        Click(window, "PostDocumentButton");
    }

    /// <summary>逐一開啟、不做任何修改就儲存，內容、狀態與傳票都必須和原本相同。</summary>
    private static void AssertUnchangedAfterSaving(MainWindow window)
    {
        var page = Page<DocumentsViewModel>(window);
        foreach (var id in page.Items.Where(row => !row.Item.IsRemoved).Select(row => row.Item.Id).ToList())
        {
            page.Selected = page.Items.Single(row => row.Item.Id == id);
            var before = page.Detail!;
            page.EditCommand.Execute(null);
            Settle(window);
            page.SaveCommand.Execute(null);
            Settle(window);

            Assert.True(page.Error is null, $"{before.Input.Type} {before.Input.Number}：{page.Error}");
            Assert.Equal((before.Input, before.StatusName, before.VoucherNumber), (page.Detail!.Input, page.Detail.StatusName, page.Detail.VoucherNumber));
        }
    }
}
