using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>期限提醒：依未完成的工作安排系統通知，並說明目前的狀態。</summary>
/// <param name="isTestData">測試資料不可安排通知，否則會取代正式資料的提醒。</param>
public sealed partial class ReminderViewModel(Workspace workspace, IReminderScheduler scheduler, bool isTestData) : ObservableObject
{
    private Task _last = Task.CompletedTask;

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    /// <summary>還沒詢問過使用者，可以按「開啟提醒」。</summary>
    [ObservableProperty]
    public partial bool CanTurnOn { get; private set; }

    /// <summary>依目前的狀態重新安排。前一次還沒完成時接在後面執行，最後留下的才會是最新的。</summary>
    public Task UpdateAsync() => _last = RunAsync(_last, ask: false);

    [RelayCommand]
    private Task TurnOnAsync() => _last = RunAsync(_last, ask: true);

    private async Task RunAsync(Task previous, bool ask)
    {
        // 前一次失敗時也要繼續，否則之後都不會再安排
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        if (isTestData)
        {
            StatusText = "目前使用測試資料，不會安排提醒。";
            return;
        }

        try
        {
            var access = ask ? await scheduler.RequestAccessAsync() : await scheduler.GetAccessAsync();
            CanTurnOn = access == ReminderAccess.NotAsked;
            StatusText = access switch
            {
                ReminderAccess.Allowed => await ScheduleAsync(),
                ReminderAccess.Denied => "提醒已關閉。要開啟時，請到「系統設定 › 通知 › EzAccounting」允許通知，再重新開啟本程式。",
                ReminderAccess.NotAsked => ask ? "系統沒有完成詢問。請再按一次「開啟提醒」，或到「系統設定 › 通知」允許 EzAccounting。" : "",
                _ when workspace.Host == HostSystem.Windows => "Windows 版還沒有系統通知，期限快到時不會提醒。請定期開啟本程式，在這一頁查看期限。",
                _ => "這個執行方式不能使用系統通知。請用打包後的 EzAccounting.app 開啟。",
            };
        }
        catch (UserErrorException exception)
        {
            StatusText = $"沒有安排提醒：{exception.Message}";
        }
        catch (Exception)
        {
            // 在背景執行，沒有其他地方會顯示這個錯誤
            StatusText = "提醒安排失敗，請自行留意期限，並重新開啟本程式再試。";
            throw;
        }
    }

    private async Task<string> ScheduleAsync()
    {
        var reminders = workspace.Tasks.Reminders();
        var count = await scheduler.ReplaceAllAsync(reminders);
        return count == reminders.Count
            ? "提醒已開啟：期限前 10、5、1 天，以及逾期後的隔天，上午 9 點通知，不開啟本程式也會通知。要關閉時，請到「系統設定 › 通知」。"
            : $"有 {reminders.Count - count} 則提醒無法安排，請自行留意期限。";
    }
}
