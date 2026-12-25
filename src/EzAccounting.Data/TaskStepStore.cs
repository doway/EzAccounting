using System.Globalization;
using EzAccounting.Core;

namespace EzAccounting.Data;

public sealed record StoredTaskStep(string Task, string Period, string Step, DateTimeOffset CompletedAt);

/// <summary>使用者標示完成的步驟。只是備忘，不影響帳務。</summary>
public sealed class TaskStepStore
{
    private readonly LedgerDatabase _database;

    internal TaskStepStore(LedgerDatabase database) => _database = database;

    public IReadOnlyList<StoredTaskStep> List() => _database.Read(connection => connection.Query(
        "SELECT task, period, step, completed_at_utc FROM task_step ORDER BY id",
        reader => new StoredTaskStep(
            reader.GetString(0), reader.GetString(1), reader.GetString(2), DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture))));

    /// <summary>標示完成；已經標示過時更新為現在的時間。</summary>
    public void Complete(string task, string period, string step) => _database.Write(connection => connection.Execute(
        """
        INSERT INTO task_step (id, task, period, step, completed_at_utc) VALUES ($id, $task, $period, $step, $now)
        ON CONFLICT (task, period, step) DO UPDATE SET completed_at_utc = excluded.completed_at_utc
        """,
        ("$id", Ulid.NewUlid()), ("$task", task), ("$period", period), ("$step", step), ("$now", _database.TimeProvider.UtcText())));

    public void Clear(string task, string period, string step) => _database.Write(connection => connection.Execute(
        "DELETE FROM task_step WHERE task = $task AND period = $period AND step = $step", ("$task", task), ("$period", period), ("$step", step)));
}
