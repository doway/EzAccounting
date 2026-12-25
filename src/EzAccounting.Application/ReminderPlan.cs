using System.Globalization;
using EzAccounting.Tax;

namespace EzAccounting.Application;

/// <summary>把還沒完成的工作轉成通知清單。通知會出現在鎖定畫面，所以不顯示金額。</summary>
internal static class ReminderPlan
{
    /// <summary>系統對預先安排的通知有數量上限，只安排最近的。每次開啟程式都會重新安排。</summary>
    private const int Limit = 60;

    private static readonly int[] DaysBefore = [10, 5, 1];
    private static readonly TimeOnly At = new(9, 0);

    /// <param name="now">電腦所在時區的現在時間。</param>
    public static IReadOnlyList<Reminder> Create(IEnumerable<(TaskItem Item, TaxDeadline Deadline)> pending, DateTime now) =>
    [
        .. pending.SelectMany(task => DaysBefore.Select(days => Before(task.Item, task.Deadline, days)).Append(Overdue(task.Item, task.Deadline)))
            .Where(reminder => reminder.At > now).OrderBy(reminder => reminder.At).ThenBy(reminder => reminder.Id, StringComparer.Ordinal).Take(Limit),
    ];

    private static Reminder Before(TaskItem item, TaxDeadline deadline, int days)
    {
        var due = deadline.DueOn.ToString("M 月 d 日", CultureInfo.InvariantCulture);
        var body = (deadline.Task, days) switch
        {
            (TaxTask.Vat, 10) => $"期限是 {due}。請先到電子發票平台下載媒體申報檔，申報期間產製可能要 2 到 3 天。沒有銷售也要申報。",
            (TaxTask.Vat, 5) => $"期限是 {due}。請產生申報檔，並在官方軟體審核。",
            (TaxTask.Vat, _) => $"期限是 {due}。請完成繳稅與上傳，再標示已申報。",
            _ => $"期限是 {due}。完成後請在「待辦」標示完成。",
        };
        return new Reminder($"{item.Id}:{days}", deadline.DueOn.AddDays(-days).ToDateTime(At), $"{item.Name}：{(days == 1 ? "明天" : $"{days} 天後")}到期", body);
    }

    private static Reminder Overdue(TaskItem item, TaxDeadline deadline) => new(
        $"{item.Id}:overdue", deadline.ExtendedDueOn.AddDays(1).ToDateTime(At), $"{item.Name}：已逾期", "還沒標示完成，請盡快補辦。");
}
