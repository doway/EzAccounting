using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

public sealed partial class PeriodsViewModel(Workspace workspace) : PageViewModel
{
    public override string Title => "關帳";

    public ObservableCollection<PeriodItem> Items { get; } = [];

    public override void Refresh() => Try(Reload);

    private void Reload()
    {
        Items.Clear();
        foreach (var item in workspace.Periods.List())
        {
            Items.Add(item);
        }
    }

    [RelayCommand]
    private void Close(PeriodItem item) => Ask(
        $"確定要關閉 {item.Month} 嗎？關帳後，這個月不能再新增、修改或刪除任何傳票，也無法重新開放。關帳前會自動備份。",
        $"關閉 {item.Month}",
        () =>
        {
            var backup = workspace.Periods.Close(item.Month);
            Reload();
            Notice = $"{item.Month} 已關帳。關帳前的備份：{backup}";
        });
}
