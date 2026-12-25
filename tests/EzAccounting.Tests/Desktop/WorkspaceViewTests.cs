using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Desktop;
using EzAccounting.Tests.Data;

namespace EzAccounting.Tests.Desktop;

/// <summary>主要畫面的操作。使用真正的資料庫，今天固定為 2026-03-10。</summary>
public sealed class WorkspaceViewTests : IDisposable
{
    private readonly TestDirectory _directory = new();
    private readonly TestClock _clock = new("2026-03-10 09:00");

    public void Dispose() => _directory.Dispose();

    [AvaloniaFact]
    public async Task 從設定到記下第一筆支出()
    {
        var window = await OpenAsync(setUp: false);
        Type(window, "NameBox", "測試有限公司");
        Type(window, "BusinessTaxIdBox", "12345678");
        Type(window, "CapitalBox", "100,000");
        Click(window, "FinishButton");

        Assert.Contains("統一編號不正確", Find<SelectableTextBlock>(window, "ErrorText").Text);
        Assert.Equal("測試有限公司", Find<TextBox>(window, "NameBox").Text);

        Find<TextBox>(window, "BusinessTaxIdBox").Text = "";
        Click(window, "FinishButton");

        var vouchers = Page<VouchersViewModel>(window);
        Assert.Equal("開業資本額", Assert.Single(vouchers.Items).Item.Description);

        Click(window, "NewButton");
        Type(window, "DescriptionBox", "文具");
        Type(window, "AmountBox", "1500");
        Choose(window, "ToBox", "6113 文具用品");
        Choose(window, "FromBox", "2393 業主（股東）往來");
        Settle(window);
        Assert.Equal(
            [new LineDisplay("6113 文具用品", "1,500", "", ""), new LineDisplay("2393 業主（股東）往來", "", "1,500", "")], vouchers.Editor!.Preview);
        Click(window, "SaveAndPostButton");

        Assert.Null(vouchers.Editor);
        Assert.Equal("已過帳，號碼 2026-0002。", Find<SelectableTextBlock>(window, "NoticeText").Text);
        Assert.Equal("號碼 2026-0002", Find<TextBlock>(window, "DetailNumber").Text);
    }

    [AvaloniaFact]
    public async Task 過帳失敗時保留輸入並說明差額()
    {
        var window = await OpenAsync();
        var vouchers = Page<VouchersViewModel>(window);
        Click(window, "NewButton");
        vouchers.Editor!.SelectedMode = VoucherEditorViewModel.Modes.Single(option => option.Mode == EntryMode.General);
        var lines = vouchers.Editor.Lines;
        (lines[0].Account, lines[0].Debit) = (Account(vouchers, "1113"), "5,000");
        (lines[1].Account, lines[1].Credit) = (Account(vouchers, "311"), "1000");
        Settle(window);
        Assert.Contains("相差 4,000", Find<TextBlock>(window, "TotalsText").Text);

        Click(window, "SaveAndPostButton");

        Assert.Equal("借方與貸方相差 4,000 元，請修正後再過帳。", Find<SelectableTextBlock>(window, "ErrorText").Text);
        Assert.Equal("5,000", vouchers.Editor!.Lines[0].Debit);

        vouchers.Editor.Lines[1].Credit = "5000";
        Click(window, "SaveAndPostButton");
        Assert.Equal("2026-0001", Assert.Single(vouchers.Items).Item.Number);
    }

    [AvaloniaTheory]
    [InlineData(EntryMode.General)]
    [InlineData(EntryMode.Expense)]
    public async Task 記帳途中去新增科目再回來時輸入還在而且可以選到新科目(EntryMode mode)
    {
        var window = await OpenAsync();
        var shell = Shell(window);
        var vouchers = Page<VouchersViewModel>(window);
        Click(window, "NewButton");
        var editor = vouchers.Editor!;
        editor.SelectedMode = VoucherEditorViewModel.Modes.Single(option => option.Mode == mode);
        Settle(window);
        if (mode == EntryMode.General)
        {
            (editor.Lines[0].Account, editor.Lines[0].Debit) = (Account(vouchers, "6113"), "5");
            (editor.Lines[1].Account, editor.Lines[1].Credit) = (Account(vouchers, "1113"), "5");
        }
        else
        {
            Choose(window, "ToBox", "6113 文具用品");
            Choose(window, "FromBox", "1113 銀行存款");
        }

        Settle(window);
        Assert.False(vouchers.NewCommand.CanExecute(null));

        shell.SelectedPage = shell.Pages.OfType<AccountsViewModel>().Single();
        Settle(window);
        var accounts = Page<AccountsViewModel>(window);
        (accounts.NewCode, accounts.NewName, accounts.NewType) = ("611301", "印表機耗材", accounts.Types.Single(type => type.Name == "營業費用"));
        accounts.AddCommand.Execute(null);
        Assert.Null(accounts.Error);
        shell.SelectedPage = vouchers;
        Settle(window);

        Assert.Same(editor, vouchers.Editor);
        Assert.Contains(editor.ToChoices, item => item.Code == "611301");
        if (mode == EntryMode.General)
        {
            Assert.Equal(["6113", "1113"], editor.Lines.Select(line => line.Account?.Code));
            Assert.Contains(editor.Lines[0].Choices, item => item.Code == "611301");
            editor.SelectedMode = VoucherEditorViewModel.Modes.Single(option => option.Mode == EntryMode.Opening);
            Settle(window);
            Assert.Equal(["6113", "1113"], editor.Lines.Select(line => line.Account?.Code));
        }
        else
        {
            Assert.Equal(("6113", "1113"), (editor.To?.Code, editor.From?.Code));
        }
    }

    [AvaloniaTheory]
    [InlineData("1.234")]
    [InlineData("99999999999999999999")]
    [InlineData("99999999999999999999999999999999999999")]
    [InlineData("-5")]
    [InlineData("abc")]
    public async Task 金額不正確時顯示中文說明並保留輸入(string amount)
    {
        var window = await OpenAsync();
        var vouchers = Page<VouchersViewModel>(window);
        Click(window, "NewButton");
        Choose(window, "ToBox", "6113 文具用品");
        Choose(window, "FromBox", "1113 銀行存款");
        Type(window, "AmountBox", amount);
        Click(window, "SaveAndPostButton");
        AssertRejected();
        Assert.Equal(amount, vouchers.Editor!.Amount);

        vouchers.Editor.SelectedMode = VoucherEditorViewModel.Modes.Single(option => option.Mode == EntryMode.General);
        var lines = vouchers.Editor.Lines;
        (lines[0].Account, lines[0].Debit) = (Account(vouchers, "6113"), amount);
        (lines[1].Account, lines[1].Credit) = (Account(vouchers, "1113"), amount);
        Settle(window);
        vouchers.ClearMessages();
        Click(window, "SaveAndPostButton");
        AssertRejected();
        Assert.Equal(amount, lines[0].Debit);

        void AssertRejected()
        {
            Assert.Matches(@"\p{IsCJKUnifiedIdeographs}", vouchers.Error);
            Assert.NotNull(vouchers.Editor);
            Assert.DoesNotContain(vouchers.Items, row => row.Item.IsPosted);
        }
    }

    [AvaloniaTheory]
    [InlineData("1.234")]
    [InlineData("99999999999999999999")]
    [InlineData("-5")]
    [InlineData("abc")]
    public async Task 資本額不正確時留在設定引導(string capital)
    {
        var window = await OpenAsync(setUp: false);
        Type(window, "NameBox", "測試有限公司");
        Type(window, "CapitalBox", capital);
        Click(window, "FinishButton");

        Assert.Matches(@"\p{IsCJKUnifiedIdeographs}", Find<SelectableTextBlock>(window, "ErrorText").Text);
        Assert.Equal(capital, Find<TextBox>(window, "CapitalBox").Text);
    }

    [AvaloniaFact]
    public async Task 沖銷前先確認並顯示互相連結()
    {
        var window = await OpenAsync(capital: 100);
        var vouchers = Page<VouchersViewModel>(window);
        vouchers.Selected = vouchers.Items[0];
        Settle(window);
        Click(window, "ReverseButton");
        Assert.Single(vouchers.Items);

        Click(window, "ConfirmButton");

        Assert.Equal(2, vouchers.Items.Count);
        Assert.Equal("這張傳票沖銷了 2026-0001", Find<TextBlock>(window, "DetailLinks").Text);
        vouchers.Selected = vouchers.Items.Single(row => row.Item.Number == "2026-0001");
        Assert.Equal("已被 2026-0002 沖銷", vouchers.DetailLinks);
        Assert.False(vouchers.Detail!.CanReverse);
    }

    [AvaloniaFact]
    public async Task 草稿可以重新開啟修改與刪除()
    {
        var window = await OpenAsync();
        var vouchers = Page<VouchersViewModel>(window);
        Click(window, "NewButton");
        Type(window, "AmountBox", "20");
        Choose(window, "ToBox", "6113 文具用品");
        Choose(window, "FromBox", "1113 銀行存款");
        Click(window, "SaveDraftButton");
        Click(window, "EditButton");

        Assert.Equal(("20", "6113 文具用品", "1113 銀行存款"), (vouchers.Editor!.Amount, vouchers.Editor.To!.Display, vouchers.Editor.From!.Display));
        vouchers.Editor.Amount = "30";
        Click(window, "SaveDraftButton");
        Assert.Equal(30, Assert.Single(vouchers.Items).Item.Amount);

        Click(window, "DeleteButton");
        Click(window, "ConfirmButton");
        Assert.Empty(vouchers.Items);
        Assert.True(Find<TextBlock>(window, "HintText").IsVisible);
    }

    [AvaloniaFact]
    public async Task 關帳要確認而且取消後不變()
    {
        var window = await OpenAsync();
        var shell = Shell(window);
        shell.SelectedPage = shell.Pages.OfType<PeriodsViewModel>().Single();
        Settle(window);
        var periods = Page<PeriodsViewModel>(window);
        Assert.Equal(["2026-01"], periods.Items.Where(item => item.CanClose).Select(item => item.Month));

        periods.CloseCommand.Execute(periods.Items.Single(item => item.CanClose));
        Settle(window);
        Click(window, "CancelConfirmButton");
        Assert.All(periods.Items, item => Assert.False(item.IsClosed));

        periods.CloseCommand.Execute(periods.Items.Single(item => item.CanClose));
        Settle(window);
        Click(window, "ConfirmButton");
        Assert.True(periods.Items.Single(item => item.Month == "2026-01").IsClosed);
        Assert.Contains("before-close-2026-01", Find<SelectableTextBlock>(window, "NoticeText").Text);
    }

    [AvaloniaFact]
    public async Task 科目頁可以新增與停用()
    {
        var window = await OpenAsync();
        var shell = Shell(window);
        shell.SelectedPage = shell.Pages.OfType<AccountsViewModel>().Single();
        Settle(window);
        var accounts = Page<AccountsViewModel>(window);
        Type(window, "NewCodeBox", "611301");
        Type(window, "NewNameBox", "印表機耗材");
        Click(window, "AddAccountButton");
        Assert.Contains("類別", Find<SelectableTextBlock>(window, "ErrorText").Text);

        accounts.NewType = accounts.Types.Single(type => type.Name == "營業費用");
        Click(window, "AddAccountButton");
        accounts.Selected = accounts.Items.Single(item => item.Code == "611301");
        accounts.ToggleCommand.Execute(null);

        Assert.False(accounts.Selected!.IsActive);
        Assert.False(accounts.Items.Single(item => item.Code == "1113").CanToggle);
    }

    [AvaloniaFact]
    public async Task 公司頁顯示版本位置並可補填資料()
    {
        var window = await OpenAsync();
        var shell = Shell(window);
        Assert.True(Find<TextBlock>(window, "CustomLocationText").IsVisible);
        shell.SelectedPage = shell.Pages.OfType<CompanyViewModel>().Single();
        Settle(window);

        Assert.Matches(@"^版本 \d+\.\d+\.\d+\.\d+$", Find<CompanyView, TextBlock>(window, "VersionText").Text);
        Assert.Equal($"資料庫版本 {MigrationScript.LoadEmbedded().Count}", Find<TextBlock>(window, "DatabaseVersionText").Text);
        Assert.Equal(_directory.Path, Find<CompanyView, SelectableTextBlock>(window, "DataDirectoryText").Text);
        Assert.False(Find<CalendarDatePicker>(window, "OpenedOnBox").IsEnabled);

        Type(window, "BusinessTaxIdBox", "04595257");
        Click(window, "SaveCompanyButton");
        Assert.Equal("已儲存公司資料。", Find<SelectableTextBlock>(window, "NoticeText").Text);
    }

    [AvaloniaFact]
    public async Task 最小尺寸下每一頁都不需要左右捲動且內容都在範圍內()
    {
        var window = await OpenAsync(capital: 1_234_567_890.12m);
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        var shell = Shell(window);
        foreach (var page in shell.Pages)
        {
            shell.SelectedPage = page;
            if (page is VouchersViewModel vouchers)
            {
                vouchers.Selected = vouchers.Items[0];
            }

            Settle(window);
            AssertFits(window, page.Title);
            Snapshot(window, page.Title);
        }

        shell.SelectedPage = shell.Pages[0];
        foreach (var mode in VoucherEditorViewModel.Modes)
        {
            ((VouchersViewModel)shell.Pages[0]).CancelEditCommand.Execute(null);
            ((VouchersViewModel)shell.Pages[0]).NewCommand.Execute(null);
            ((VouchersViewModel)shell.Pages[0]).Editor!.SelectedMode = mode;
            Settle(window);
            AssertFits(window, mode.Name);
            Snapshot(window, mode.Name);
        }
    }

    private static void AssertFits(Window window, string page)
    {
        var controls = window.GetVisualDescendants().OfType<Control>().Where(control =>
            control.IsEffectivelyVisible && control is Button or TextBox or ComboBox or CalendarDatePicker && control.Bounds.Width > 0
            && control.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>() is null);
        foreach (var control in controls)
        {
            var right = control.TranslatePoint(new Point(control.Bounds.Width, 0), window)!.Value.X;
            Assert.True(right <= window.Width + 0.5, $"{page}：{control.GetType().Name} {control.Name} 超出右邊 {right}");
        }

        // 金額被截斷會讓人看錯數字：文字需要的寬度不可大於實際分到的寬度
        foreach (var text in window.GetVisualDescendants().OfType<TextBlock>().Where(text =>
            text.IsEffectivelyVisible && text.Text is { Length: > 0 } value && char.IsAsciiDigit(value[^1])))
        {
            var ancestors = text.GetVisualAncestors().OfType<Control>().Where(control => control.Bounds.Width > 0);
            Assert.All(ancestors, ancestor =>
                Assert.True(text.TranslatePoint(new Point(text.Bounds.Width, 0), ancestor)!.Value.X <= ancestor.Bounds.Width + 0.5, $"{page}：{text.Text} 被截斷"));
        }
    }

    /// <summary>設定環境變數時把畫面存成圖片，供人工檢查版面。</summary>
    internal static void Snapshot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("EZACCOUNTING_SNAPSHOT_DIR") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            window.CaptureRenderedFrame()!.Save(Path.Combine(directory, $"{name}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
    }

    private async Task<MainWindow> OpenAsync(bool setUp = true, decimal capital = 0)
    {
        if (setUp)
        {
            var ready = new DatabaseInitializer(_directory.Path).Initialize();
            new Ledger(ready.DatabasePath, _clock).Company.SetUp(new CompanyProfile("測試有限公司", new DateOnly(2026, 1, 15)), capital);
        }

        var service = new StartupService(DataLocation.Resolve(_directory.Path), directory => new DatabaseInitializer(directory).Initialize(), _clock);
        var window = new MainWindow { DataContext = new MainWindowViewModel(service) };
        window.Show();
        await MainWindowTests.WaitUntilStarted(window);
        Settle(window);
        return window;
    }

    private static ShellViewModel Shell(MainWindow window) => (ShellViewModel)((MainWindowViewModel)window.DataContext!).Content!;

    private static T Page<T>(MainWindow window)
        where T : PageViewModel => (T)Shell(window).SelectedPage;

    private static AccountItem Account(VouchersViewModel vouchers, string code) => vouchers.Editor!.ToChoices.Single(item => item.Code == code);

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static T Find<T>(Window window, string name)
        where T : Control => window.GetVisualDescendants().OfType<T>().First(control => control.Name == name && control.IsEffectivelyVisible);

    private static T Find<TParent, T>(Window window, string name)
        where TParent : Control
        where T : Control =>
        window.GetVisualDescendants().OfType<TParent>().Single().GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static void Type(Window window, string name, string text)
    {
        var box = Find<TextBox>(window, name);
        box.Focus();
        box.SelectAll();
        window.KeyTextInput(text);
        Settle(window);
        Assert.Equal(text, box.Text);
    }

    private static void Choose(Window window, string name, string display)
    {
        var box = Find<ComboBox>(window, name);
        box.SelectedItem = box.ItemsSource!.Cast<AccountItem>().Single(item => item.Display == display);
        Settle(window);
    }

    private static void Click(Window window, string name)
    {
        var button = Find<Button>(window, name);
        button.BringIntoView();
        Settle(window);
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Settle(window);
    }
}
