using EzAccounting.Application;

namespace EzAccounting.Tests.Desktop;

/// <summary>記錄安排了哪些通知，不會接觸系統。</summary>
public sealed class FakeReminderScheduler : IReminderScheduler
{
    public ReminderAccess Access { get; set; } = ReminderAccess.NotAsked;

    /// <summary>使用者在系統詢問時的回答。</summary>
    public ReminderAccess Answer { get; set; } = ReminderAccess.Allowed;

    public int RequestCount { get; private set; }

    /// <summary>任何一種呼叫的次數。</summary>
    public int CallCount { get; private set; }

    public IReadOnlyList<Reminder>? Scheduled { get; private set; }

    public Task<ReminderAccess> GetAccessAsync()
    {
        CallCount++;
        return Task.FromResult(Access);
    }

    public Task<ReminderAccess> RequestAccessAsync()
    {
        CallCount++;
        RequestCount++;
        Access = Answer;
        return Task.FromResult(Access);
    }

    public Task<int> ReplaceAllAsync(IReadOnlyList<Reminder> reminders)
    {
        CallCount++;
        Scheduled = reminders;
        return Task.FromResult(reminders.Count);
    }
}
