using System.Runtime.InteropServices;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>以 macOS 的 UserNotifications 安排通知。</summary>
internal sealed class MacReminderScheduler : IReminderScheduler
{
    private const nint AlertAndSound = (1 << 2) | (1 << 1);

    private static readonly bool IsAvailable = OperatingSystem.IsMacOS() && Load();

    private static nint Center => ObjectiveC.Send(ObjectiveC.Class("UNUserNotificationCenter"), "currentNotificationCenter");

    public async Task<ReminderAccess> GetAccessAsync()
    {
        if (!IsAvailable)
        {
            return ReminderAccess.Unavailable;
        }

        // UNAuthorizationStatus：0 未詢問、1 拒絕、2 允許、3 以上是暫時允許
        var status = await ObjectiveC.CompleteAsync(
            block => ObjectiveC.Send(Center, "getNotificationSettingsWithCompletionHandler:", block),
            (settings, _) => ObjectiveC.Send(settings, "authorizationStatus"));
        return status switch
        {
            0 => ReminderAccess.NotAsked,
            1 => ReminderAccess.Denied,
            _ => ReminderAccess.Allowed,
        };
    }

    public async Task<ReminderAccess> RequestAccessAsync()
    {
        if (!IsAvailable)
        {
            return ReminderAccess.Unavailable;
        }

        await ObjectiveC.CompleteAsync(
            block => ObjectiveC.Send(Center, "requestAuthorizationWithOptions:completionHandler:", AlertAndSound, block), (_, _) => true);
        return await GetAccessAsync();
    }

    public async Task<int> ReplaceAllAsync(IReadOnlyList<Reminder> reminders)
    {
        if (!IsAvailable)
        {
            return 0;
        }

        ObjectiveC.InPool(() => ObjectiveC.Send(Center, "removeAllPendingNotificationRequests"));
        var added = 0;
        foreach (var reminder in reminders)
        {
            // 第二個參數是 NSError，沒有錯誤時為 0；這個區塊只有一個參數
            var succeeded = await ObjectiveC.CompleteAsync(
                block => ObjectiveC.Send(Center, "addNotificationRequest:withCompletionHandler:", Request(reminder), block), (error, _) => error == 0);
            added += succeeded ? 1 : 0;
        }

        return added;
    }

    /// <summary>沒有 Bundle ID 時（例如 dotnet run），取得通知中心會讓整個程式結束，所以要先確認。</summary>
    private static bool Load()
    {
        var hasIdentifier = false;
        if (NativeLibrary.TryLoad("/System/Library/Frameworks/UserNotifications.framework/UserNotifications", out _))
        {
            ObjectiveC.InPool(() => hasIdentifier =
                ObjectiveC.Send(ObjectiveC.Send(ObjectiveC.Class("NSBundle"), "mainBundle"), "bundleIdentifier") != 0);
        }

        return hasIdentifier;
    }

    private static nint Request(Reminder reminder)
    {
        var content = Create("UNMutableNotificationContent");
        ObjectiveC.Send(content, "setTitle:", ObjectiveC.Text(reminder.Title));
        ObjectiveC.Send(content, "setBody:", ObjectiveC.Text(reminder.Body));
        ObjectiveC.Send(content, "setSound:", ObjectiveC.Send(ObjectiveC.Class("UNNotificationSound"), "defaultSound"));

        var date = Create("NSDateComponents");
        ObjectiveC.Send(date, "setYear:", reminder.At.Year);
        ObjectiveC.Send(date, "setMonth:", reminder.At.Month);
        ObjectiveC.Send(date, "setDay:", reminder.At.Day);
        ObjectiveC.Send(date, "setHour:", reminder.At.Hour);
        ObjectiveC.Send(date, "setMinute:", reminder.At.Minute);
        var trigger = ObjectiveC.Send(
            ObjectiveC.Class("UNCalendarNotificationTrigger"), "triggerWithDateMatchingComponents:repeats:", date, 0);
        return ObjectiveC.Send(
            ObjectiveC.Class("UNNotificationRequest"), "requestWithIdentifier:content:trigger:", ObjectiveC.Text(reminder.Id), content, trigger);
    }

    private static nint Create(string className) =>
        ObjectiveC.Send(ObjectiveC.Send(ObjectiveC.Send(ObjectiveC.Class(className), "alloc"), "init"), "autorelease");
}
