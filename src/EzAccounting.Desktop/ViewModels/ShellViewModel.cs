using CommunityToolkit.Mvvm.ComponentModel;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>主要畫面：左側選頁面，右側是頁面內容。</summary>
public sealed partial class ShellViewModel : ObservableObject
{
    public ShellViewModel(Workspace workspace, DataInfo data)
    {
        Data = data;
        Pages =
        [
            new VouchersViewModel(workspace),
            new DocumentsViewModel(workspace),
            new VatReturnViewModel(workspace),
            new AccountsViewModel(workspace),
            new PeriodsViewModel(workspace),
            new CompanyViewModel(workspace, data),
        ];
        SelectedPage = Pages[0];
    }

    public DataInfo Data { get; }

    public string CustomLocationNotice => DataInfo.CustomLocationNotice;

    public IReadOnlyList<PageViewModel> Pages { get; }

    [ObservableProperty]
    public partial PageViewModel SelectedPage { get; set; }

    partial void OnSelectedPageChanged(PageViewModel value)
    {
        value.ClearMessages();
        value.Refresh();
    }
}
