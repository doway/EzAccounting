using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

public sealed partial class AccountsViewModel(Workspace workspace) : PageViewModel
{
    public override string Title => "科目";

    public ObservableCollection<AccountItem> Items { get; } = [];

    public IReadOnlyList<AccountTypeOption> Types => workspace.Accounts.Types;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText))]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand), nameof(ToggleCommand), nameof(DeleteCommand))]
    public partial AccountItem? Selected { get; set; }

    [ObservableProperty]
    public partial string EditName { get; set; } = "";

    [ObservableProperty]
    public partial string NewCode { get; set; } = "";

    [ObservableProperty]
    public partial string NewName { get; set; } = "";

    [ObservableProperty]
    public partial AccountTypeOption? NewType { get; set; }

    public string ToggleText => Selected is { IsActive: false } ? "重新啟用" : "停用";

    private bool HasSelection => Selected is not null;

    private bool CanToggle => Selected is { CanToggle: true };

    private bool CanDelete => Selected is { CanDelete: true };

    public override void Refresh() => Try(Reload);

    partial void OnSelectedChanged(AccountItem? value) => EditName = value?.Name ?? "";

    private void Reload()
    {
        var selectedId = Selected?.Id;
        Items.Clear();
        foreach (var item in workspace.Accounts.List())
        {
            Items.Add(item);
        }

        Selected = Items.FirstOrDefault(item => item.Id == selectedId);
    }

    [RelayCommand]
    private void Add()
    {
        if (Try(
            () =>
            {
                workspace.Accounts.Add(NewCode, NewName, NewType?.Value ?? "");
                Reload();
            },
            $"已新增科目 {NewCode.Trim()} {NewName.Trim()}。"))
        {
            (NewCode, NewName) = ("", "");
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Rename() => Change(id => workspace.Accounts.Rename(id, EditName), "已改名。");

    [RelayCommand(CanExecute = nameof(CanToggle))]
    private void Toggle() => Change(id => workspace.Accounts.SetActive(id, !Selected!.IsActive), Selected!.IsActive ? "已停用。" : "已重新啟用。");

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        var item = Selected!;
        Ask($"要刪除科目「{item.Display}」嗎？", "刪除", () =>
        {
            workspace.Accounts.Delete(item.Id);
            Reload();
            Notice = "已刪除。";
        });
    }

    private void Change(Action<string> action, string notice) => Try(
        () =>
        {
            action(Selected!.Id);
            Reload();
        },
        notice);
}
