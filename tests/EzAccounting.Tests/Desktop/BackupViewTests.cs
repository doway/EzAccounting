using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using EzAccounting.Application;
using EzAccounting.Data;
using EzAccounting.Desktop;
using EzAccounting.Tests.Data;

namespace EzAccounting.Tests.Desktop;

/// <summary>備份頁、還原畫面、待辦頁提醒與關閉時的備份。今天固定為 2026-03-10。</summary>
public sealed class BackupViewTests : WindowTest, IDisposable
{
    private readonly TestDirectory _outside = new();
    private readonly string _folder;

    public BackupViewTests()
        : base("2026-03-10 09:00")
    {
        _folder = _outside.File("外接硬碟");
        Directory.CreateDirectory(_folder);
    }

    void IDisposable.Dispose()
    {
        _outside.Dispose();
        Dispose();
    }

    [AvaloniaFact]
    public async Task 從待辦提醒到第一次備份()
    {
        var window = await OpenAsync(startOnHome: true);
        Assert.StartsWith("還沒有選擇備份位置。", Find<TextBlock>(window, "BackupWarning").Text);
        Click(window, "OpenBackupButton");
        var page = Page<BackupViewModel>(window);
        Assert.False(Find<Button>(window, "BackUpButton", mustBeVisible: false).IsEffectivelyVisible);

        await page.ChooseFolderAsync(DataDirectory);
        Settle(window);
        Assert.StartsWith("備份不能放在程式的資料資料夾內", Find<SelectableTextBlock>(window, "ErrorText").Text);

        await page.ChooseFolderAsync(_folder);
        Settle(window);
        Assert.Equal($"已備份：{Files().Single()}", Find<SelectableTextBlock>(window, "NoticeText").Text);
        Assert.Equal(_folder, Find<SelectableTextBlock>(window, "BackupFolder").Text);
        Assert.Equal("2026-03-10 09:00，EzAccounting-20260310-090000.ezbackup", Find<SelectableTextBlock>(window, "LastBackup").Text);
        Snapshot(window, "備份");

        Shell(window).SelectedPage = Shell(window).Pages[0];
        Settle(window);
        Assert.Null(((HomeViewModel)Shell(window).SelectedPage).BackupWarning);
    }

    [AvaloniaFact]
    public async Task 設定密碼前警告並用密碼還原()
    {
        var window = await OpenAsync(capital: 100_000);
        var page = Open<BackupViewModel>(window);
        await page.ChooseFolderAsync(_folder);
        Type(window, "BackupPasswordBox", "一人公司的密碼");
        Type(window, "RepeatedPasswordBox", "一人公司的密碼x");
        Click(window, "SetPasswordButton");
        Assert.StartsWith("密碼至少", Find<SelectableTextBlock>(window, "ErrorText").Text);

        Type(window, "BackupPasswordBox", "一人公司的密碼x");
        Click(window, "SetPasswordButton");
        Assert.StartsWith("忘記密碼時", Find<TextBlock>(window, "ConfirmText").Text);
        Assert.False(page.Status.IsEncrypted);
        Click(window, "ConfirmButton");
        Assert.True(page.Status.IsEncrypted);
        Assert.Equal("", Find<TextBox>(window, "BackupPasswordBox").Text);

        File.Delete(Files().Single());
        Click(window, "BackUpButton");
        await Idle(window, page);
        Now = "2026-03-10 10:30";
        OpenWorkspace().Vouchers.SaveDraft(null, Rent(OpenWorkspace()));

        await page.Restore.SelectAsync(Files().Single());
        Settle(window);
        Assert.Null(page.Restore.Preview);
        Type(window, "RestorePasswordBox", "錯誤的密碼");
        Click(window, "CheckBackupButton");
        await Idle(window, page.Restore);
        Assert.StartsWith("密碼錯誤", page.Restore.Error);
        Type(window, "RestorePasswordBox", "一人公司的密碼x");
        Click(window, "CheckBackupButton");
        await Idle(window, page.Restore);
        Assert.Contains("會取代目前所有的帳務資料", Find<TextBlock>(window, "RestoreConfirmText").Text);
        Assert.StartsWith("目前的資料比較新。", Find<SelectableTextBlock>(window, "RestoreWarning").Text);
        Find<Button>(window, "RestoreButton").BringIntoView();
        Settle(window);
        Snapshot(window, "備份-還原");

        // 確認前資料沒有改變
        Assert.Equal(2, OpenWorkspace().Vouchers.List().Count);
        Click(window, "RestoreButton");
        await Restarted(window);
        Assert.StartsWith("已還原。", Page<BackupViewModel>(window).Notice);
        Assert.Single(OpenWorkspace().Vouchers.List());

        // 復原也要先比較再確認
        var restored = Page<BackupViewModel>(window);
        Assert.Contains("2026-03-10 10:30", Find<TextBlock>(window, "UndoText").Text);
        Click(window, "UndoRestoreButton");
        await Idle(window, restored.Restore);
        Assert.Equal("還原前的資料", Find<TextBlock>(window, "RestoreFileName").Text);
        Click(window, "RestoreButton");
        await Restarted(window);
        Assert.Equal(2, OpenWorkspace().Vouchers.List().Count);
    }

    [AvaloniaFact]
    public async Task 取消還原後清除暫存()
    {
        var window = await OpenAsync();
        var page = Open<BackupViewModel>(window);
        await page.ChooseFolderAsync(_folder);
        await page.Restore.SelectAsync(Files().Single());
        Settle(window);
        Assert.NotEmpty(Directory.GetDirectories(DataDirectory, ".staging-*"));

        Click(window, "CancelRestoreButton");

        Assert.Null(page.Restore.Preview);
        Assert.Empty(Directory.GetDirectories(DataDirectory, ".staging-*"));

        await page.Restore.SelectAsync(Path.Combine(_folder, "不存在.ezbackup"));
        Settle(window);
        Assert.StartsWith("無法讀取這個備份檔", page.Restore.Error);
        Assert.Null(page.Restore.FileName);
    }

    [AvaloniaFact]
    public async Task 全新安裝時不必設定就能還原()
    {
        var backup = BackupFromOtherComputer();
        var window = await OpenAsync(setUp: false);
        var setup = (SetupViewModel)((MainWindowViewModel)window.DataContext!).Content!;
        Find<Expander>(window, "RestoreExpander").IsExpanded = true;
        await setup.Restore.SelectAsync(backup);
        Settle(window);
        Assert.Equal("備份檢查通過，可以還原。", Find<TextBlock>(window, "RestoreConfirmText").Text);
        Snapshot(window, "設定-還原");

        Click(window, "RestoreButton");
        await Restarted(window);

        Assert.Equal("已還原。", Page<BackupViewModel>(window).Notice);
        Assert.Null(Page<BackupViewModel>(window).UndoText);
        Assert.Equal("另一台的公司", OpenWorkspace().Company.Find()!.Name);
    }

    [AvaloniaFact]
    public async Task 資料庫損毀時可以還原並保留損毀的檔案()
    {
        var backup = BackupFromOtherComputer();
        var database = Path.Combine(DataDirectory, "ezaccounting.db");
        var damaged = Enumerable.Repeat((byte)'x', 5000).ToArray();
        await File.WriteAllBytesAsync(database, damaged, TestContext.Current.CancellationToken);
        var window = await OpenAsync(setUp: false);
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Settle(window);
        Assert.Contains("從備份還原", Find<SelectableTextBlock>(window, "FailureDescription").Text);
        Assert.Equal("從備份還原…", Find<Button>(window, "PickBackupButton").Content);
        Snapshot(window, "啟動失敗-還原");

        var viewModel = (MainWindowViewModel)window.DataContext!;
        await viewModel.Restore.SelectAsync(backup);
        Settle(window);
        Click(window, "RestoreButton");
        await Restarted(window);

        Assert.Equal("另一台的公司", OpenWorkspace().Company.Find()!.Name);
        Assert.Contains("原本損毀的檔案保留在", Page<BackupViewModel>(window).Notice);
        Assert.Equal(damaged, await File.ReadAllBytesAsync(Directory.GetFiles(Path.Combine(DataDirectory, "Backups"), "damaged-*.db").Single(), TestContext.Current.CancellationToken));
    }

    /// <summary>還原會取代資料庫，資料庫本身是好的時候不可以提供。</summary>
    [AvaloniaFact]
    public async Task 其他啟動失敗不提供還原()
    {
        foreach (var error in Enum.GetValues<DatabaseStartupError>().Where(error => error is not (DatabaseStartupError.Corrupt or DatabaseStartupError.NotThisApplication)))
        {
            var service = new StartupService(new DataLocation(DataDirectory, IsCustom: true), _ => throw new DatabaseStartupException(error, "測試"));
            Assert.False(Assert.IsType<StartupResult.Failed>(service.Start()).CanRestore);
            var window = new MainWindow { DataContext = new MainWindowViewModel(service, Scheduler) };
            window.Show();
            await MainWindowTests.WaitUntilStarted(window);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), button => button.Name == "PickBackupButton" && button.IsEffectivelyVisible);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task 還原失敗時回到原來的畫面()
    {
        var window = await OpenAsync();
        var page = Open<BackupViewModel>(window);
        await page.ChooseFolderAsync(_folder);
        await page.Restore.SelectAsync(Files().Single());
        Settle(window);

        // 暫存被清掉，還原時才發現
        Directory.Delete(Directory.GetDirectories(DataDirectory, ".staging-*").Single(), recursive: true);
        Click(window, "RestoreButton");
        await WaitUntil(() => page.Restore.Error is not null);
        Settle(window);

        Assert.StartsWith("還原沒有完成，資料庫維持原本的內容。", page.Restore.Error);
        Assert.Same(page, Page<BackupViewModel>(window));
        Assert.Equal("測試有限公司", OpenWorkspace().Company.Find()!.Name);
    }

    // 關閉時備份

    [AvaloniaFact]
    public async Task 關閉時備份今天的異動()
    {
        var window = await OpenAsync();
        await Open<BackupViewModel>(window).ChooseFolderAsync(_folder);
        OpenWorkspace().Vouchers.SaveDraft(null, Rent(OpenWorkspace()));
        var closed = false;
        window.Closed += (_, _) => closed = true;

        window.Close();
        Assert.False(closed);
        Settle(window);
        Assert.Equal("正在備份，完成後會自動關閉…", Find<TextBlock>(window, "LoadingText").Text);
        Assert.True(Find<Button>(window, "CloseNowButton").IsVisible);
        window.Close();

        await WaitUntil(() => closed);
        Assert.Single(Files(), path => path.Contains("自動", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task 備份位置不見時仍然可以關閉並在下次提醒()
    {
        var window = await OpenAsync();
        await Open<BackupViewModel>(window).ChooseFolderAsync(_folder);
        OpenWorkspace().Vouchers.SaveDraft(null, Rent(OpenWorkspace()));
        Directory.Delete(_folder, recursive: true);
        var closed = false;
        window.Closed += (_, _) => closed = true;

        window.Close();
        await WaitUntil(() => closed);

        window = await OpenAsync(setUp: false, startOnHome: true);
        await WaitUntil(() => ((HomeViewModel)Shell(window).SelectedPage).BackupWarning is not null);
        Settle(window);
        Assert.StartsWith("自動備份失敗：找不到備份位置", Find<TextBlock>(window, "BackupWarning").Text);
        Open<BackupViewModel>(window);
        Assert.StartsWith("自動備份失敗：找不到備份位置", Find<SelectableTextBlock>(window, "BackupError").Text);
    }

    /// <summary>⌘Q 由選單呼叫 TryShutdown；從 Dock 結束與登出由系統提出要求。視窗要能先擋下來備份，之後自己關閉。</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 結束程式時也先備份(bool requestedBySystem)
    {
        using var lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        // 平常由框架在啟動時呼叫，之後開啟的視窗才會列入結束流程
        Invoke("SubscribeGlobalEvents");
        var window = await OpenAsync();
        await Open<BackupViewModel>(window).ChooseFolderAsync(_folder);
        OpenWorkspace().Vouchers.SaveDraft(null, Rent(OpenWorkspace()));
        var closed = false;
        window.Closed += (_, _) => closed = true;
        Assert.Contains(window, lifetime.Windows);

        if (requestedBySystem)
        {
            var request = new ShutdownRequestedEventArgs();
            Invoke("OnShutdownRequested", null, request);
            Assert.True(request.Cancel);
        }
        else
        {
            Assert.False(lifetime.TryShutdown());
        }

        Assert.False(closed);
        await WaitUntil(() => closed);

        Assert.Single(Files(), path => path.Contains("自動", StringComparison.Ordinal));

        void Invoke(string method, params object?[] arguments) => typeof(ClassicDesktopStyleApplicationLifetime)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(lifetime, arguments);
    }

    /// <summary>資料庫已經取代，即使設定存不了也要重新載入，否則畫面會停在舊的資料。</summary>
    [AvaloniaFact]
    public async Task 還原後設定存不了時仍然重新載入()
    {
        var window = await OpenAsync(capital: 100_000);
        var page = Open<BackupViewModel>(window);
        await page.ChooseFolderAsync(_folder);
        OpenWorkspace().Vouchers.SaveDraft(null, Rent(OpenWorkspace()));
        await page.Restore.SelectAsync(Files().Single());
        Settle(window);
        Directory.CreateDirectory(Path.Combine(DataDirectory, "backup.json.tmp"));

        Click(window, "RestoreButton");
        await Restarted(window);

        Assert.NotSame(page, Page<BackupViewModel>(window));
        Assert.Single(OpenWorkspace().Vouchers.List());
        var previous = Directory.GetFiles(Path.Combine(DataDirectory, "Backups"), "*before-restore*").Single();
        Assert.Equal($"已還原，但無法儲存設定。要復原時，請用「從備份還原」選擇：{previous}", Page<BackupViewModel>(window).Notice);
    }

    [AvaloniaFact]
    public async Task 沒有設定備份位置時直接關閉()
    {
        var window = await OpenAsync();
        var closed = false;
        window.Closed += (_, _) => closed = true;

        window.Close();

        Assert.True(closed);
    }

    [AvaloniaFact]
    public async Task 開啟時在背景備份並更新畫面()
    {
        await File.WriteAllTextAsync(Path.Combine(DataDirectory, "backup.json"), $$"""{ "Id": "ABCDEFGHJK", "Folder": {{System.Text.Json.JsonSerializer.Serialize(_folder)}} }""", TestContext.Current.CancellationToken);
        var window = await OpenAsync(startOnHome: true);

        await WaitUntil(() => ((HomeViewModel)Shell(window).SelectedPage).BackupWarning is null);

        Assert.Equal("EzAccounting-自動-ABCDEFGHJK-20260310-090000.ezbackup", Path.GetFileName(Assert.Single(Files())));
    }

    private static T Open<T>(MainWindow window)
        where T : PageViewModel
    {
        var page = Shell(window).Pages.OfType<T>().Single();
        Shell(window).SelectedPage = page;
        Settle(window);
        return page;
    }

    private static VoucherInput Rent(Workspace workspace)
    {
        var accounts = workspace.Accounts.List().ToDictionary(account => account.Code, account => account.Id);
        return new VoucherInput(
            EntryMode.General, new DateOnly(2026, 3, 1), "租金",
            [new LineInput(accounts["6112"], 1_000, 0, ""), new LineInput(accounts["1113"], 0, 1_000, "")]);
    }

    private static async Task Idle(MainWindow window, PageViewModel page)
    {
        await WaitUntil(() => page.IsReady);
        Settle(window);
    }

    private static async Task Restarted(MainWindow window)
    {
        await WaitUntil(() => ((MainWindowViewModel)window.DataContext!).Content is ShellViewModel { SelectedPage: BackupViewModel { Notice: not null } });
        Settle(window);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; !condition(); i++)
        {
            Assert.True(i < 1_000, "等候逾時");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private List<string> Files() => [.. Directory.GetFiles(_folder, "*.ezbackup")];

    private string BackupFromOtherComputer()
    {
        using var other = new TestLedger(setUp: false);
        other.Ledger.Company.SetUp(new CompanyProfile("另一台的公司", new DateOnly(2026, 1, 1)), 50_000);
        var service = new BackupService(new DataLocation(Path.GetDirectoryName(other.DatabasePath)!, IsCustom: true), other.Clock);
        service.ChooseFolder(_folder);
        service.BackUp();
        return Files().Single();
    }
}
