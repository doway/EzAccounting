using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>待辦清單的一列。</summary>
public sealed partial class TaskRow(TaskItem item) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverdue), nameof(IsDueSoon), nameof(Opacity))]
    public partial TaskItem Item { get; set; } = item;

    public bool IsOverdue => Item.Urgency == TaskUrgency.Overdue;

    public bool IsDueSoon => Item.Urgency == TaskUrgency.DueSoon;

    public double Opacity => Item.Urgency == TaskUrgency.Done ? 0.5 : 1;
}

/// <summary>申報引導的一個步驟。</summary>
public sealed record StepRow(GuideStep Step)
{
    public string Heading => $"{(Step.State == StepState.Done ? "✓" : $"{Step.Number}.")} {Step.Name}";

    public string StateText => Step.State switch
    {
        StepState.Done => "完成",
        StepState.Current => "目前步驟",
        _ => "",
    };

    public bool IsCurrent => Step.State == StepState.Current;

    public string InstructionText => string.Join('\n', Step.Instructions.Select(text => $"• {text}"));

    public string? PageText => Step.Page switch
    {
        GuidePage.Documents => "前往憑證",
        GuidePage.VatReturn => "前往營業稅",
        GuidePage.Periods => "前往關帳",
        _ => null,
    };
}

/// <summary>上方概況的一格，點選後看明細。</summary>
public sealed record SummaryTile(string Name, string Amount, Action Open);

/// <summary>待辦：公司概況、稅務期限，以及每一期營業稅的申報引導。</summary>
/// <param name="open">前往操作的頁面並選好期別。</param>
/// <param name="openReport">開啟一張報表。</param>
/// <param name="openBackup">前往備份頁。</param>
public sealed partial class HomeViewModel(
    Workspace workspace, ReminderViewModel reminders, BackupService backups,
    Action<GuidePage, string> open, Action<ReportRequest> openReport, Action openBackup) : PageViewModel
{
    public override string Title => "待辦";

    public ReminderViewModel Reminders => reminders;

    public ObservableCollection<TaskRow> Items { get; } = [];

    /// <summary>還沒選擇備份位置、太久沒有備份或備份失敗；正常時為 null。</summary>
    [ObservableProperty]
    public partial string? BackupWarning { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<SummaryTile> Summary { get; private set; } = [];

    [ObservableProperty]
    public partial string SummaryNote { get; private set; } = "";

    [ObservableProperty]
    public partial TaskRow? Selected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoteText), nameof(Steps))]
    public partial TaskDetail? Detail { get; private set; }

    /// <summary>營業稅才有。</summary>
    [ObservableProperty]
    public partial AttachmentsViewModel? Receipts { get; private set; }

    public string NoteText => string.Join('\n', Detail?.Notes ?? []);

    public IReadOnlyList<StepRow> Steps => [.. (Detail?.Steps ?? []).Select(step => new StepRow(step))];

    public override void Refresh() => Try(() =>
    {
        Reload(Selected?.Item.Id);
        LoadSummary();
        RefreshBackup();
    });

    public void RefreshBackup() => BackupWarning = backups.Warning();

    partial void OnSelectedChanged(TaskRow? value)
    {
        if (value is not null)
        {
            ClearMessages();
            Try(() => Load(value.Item.Id));
        }
    }

    /// <summary>重新讀取，並留在同一項工作；沒有時選最急的一項。</summary>
    private void Reload(string? id)
    {
        Selected = null;
        Items.Clear();
        foreach (var item in workspace.Tasks.List())
        {
            Items.Add(new TaskRow(item));
        }

        Selected = Items.FirstOrDefault(row => row.Item.Id == id) ?? Items.FirstOrDefault();
    }

    private void LoadSummary()
    {
        var summary = workspace.Reports.Summary();
        Summary =
        [
            new("收入", InputText.Of(summary.Income), () => openReport(summary.Profit)),
            new("支出", InputText.Of(summary.Expense), () => openReport(summary.Profit)),
            new(summary.VatName, InputText.Of(summary.Vat), () => open(GuidePage.VatReturn, summary.VatPeriod)),
            new("銀行餘額", InputText.Of(summary.BankBalance), () => openReport(summary.Bank)),
        ];
        SummaryNote = $"{summary.PeriodName}，只計已過帳的傳票；預估營業稅另含還沒過帳的憑證。";
    }

    [RelayCommand]
    private void OpenBackup() => openBackup();

    [RelayCommand]
    private static void OpenSummary(SummaryTile tile) => tile.Open();

    private void Load(string id)
    {
        Detail = workspace.Tasks.Get(id);
        Receipts = Detail.Item.IsFiling ? AttachmentsViewModel.ForFiling(workspace, id) : null;
        if (Receipts is { } receipts)
        {
            // 只更新狀態與步驟，保留附件區的訊息
            receipts.Changed += () => Try(() =>
            {
                Detail = workspace.Tasks.Get(id);
                Selected!.Item = Detail.Item;
            });
        }
    }

    [RelayCommand]
    private void Mark()
    {
        var detail = Detail!;
        if (!detail.Item.IsFiling)
        {
            Change(() => workspace.Tasks.Mark(detail.Item.Id), $"{detail.Item.Name}已標示完成。");
            return;
        }

        Ask(
            $"{detail.Item.Name}確定已經用其他方式申報了嗎？標示後不再提醒這一期，本程式也不會有這一期的留抵稅額。", "已經申報",
            () => Apply(() => workspace.Tasks.Mark(detail.Item.Id), $"{detail.Item.Name}已標示為用其他方式申報。"));
    }

    [RelayCommand]
    private void Unmark() => Change(() => workspace.Tasks.Unmark(Detail!.Item.Id), "已取消標示。");

    [RelayCommand]
    private void MarkStep(StepRow row) => Change(() => workspace.Tasks.MarkStep(Detail!.Item.Id, row.Step.Code), null);

    [RelayCommand]
    private void UnmarkStep(StepRow row) => Change(() => workspace.Tasks.UnmarkStep(Detail!.Item.Id, row.Step.Code), null);

    [RelayCommand]
    private void OpenPage(StepRow row) => open(row.Step.Page, Detail!.Item.Period);

    private void Change(Action action, string? notice) => Try(() => Apply(action, notice));

    private void Apply(Action action, string? notice)
    {
        var id = Detail!.Item.Id;
        action();
        Reload(id);
        LoadSummary();
        Notice = notice;
    }
}
