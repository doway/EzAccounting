namespace EzAccounting.Application;

public enum ReminderAccess
{
    /// <summary>這個執行方式不能使用通知，例如不是打包後的程式。</summary>
    Unavailable,

    /// <summary>還沒詢問過使用者。</summary>
    NotAsked,

    Denied,

    Allowed,
}

/// <param name="Id">同一個工作的同一次提醒固定相同。</param>
/// <param name="At">電腦所在時區的時間。</param>
public sealed record Reminder(string Id, DateTime At, string Title, string Body);

/// <summary>預先安排系統通知。由各平台的介面專案實作，程式沒有開啟時也會通知。</summary>
public interface IReminderScheduler
{
    Task<ReminderAccess> GetAccessAsync();

    /// <summary>顯示系統的詢問視窗，等使用者回答。已經回答過時不會再次顯示。</summary>
    Task<ReminderAccess> RequestAccessAsync();

    /// <summary>取消先前安排的全部通知，改成這一份清單。</summary>
    /// <returns>實際安排好的數量。</returns>
    Task<int> ReplaceAllAsync(IReadOnlyList<Reminder> reminders);
}
