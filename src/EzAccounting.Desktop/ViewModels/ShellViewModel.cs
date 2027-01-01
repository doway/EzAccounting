using CommunityToolkit.Mvvm.ComponentModel;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>主要畫面：左側選頁面，右側是頁面內容。</summary>
public sealed partial class ShellViewModel : ObservableObject
{
    public ShellViewModel(
        Workspace workspace, DataInfo data, IReminderScheduler scheduler, BackupService backups, RestoreViewModel restore, AppearanceViewModel appearance)
    {
        Data = data;
        Host = workspace.Host;
        var reminders = new ReminderViewModel(workspace, scheduler, data.IsCustomLocation);
        Pages =
        [
            new HomeViewModel(workspace, reminders, backups, Open, OpenReport, () => SelectedPage = Pages!.OfType<BackupViewModel>().Single()),
            new VouchersViewModel(workspace),
            new DocumentsViewModel(workspace),
            new PayPalViewModel(workspace, OpenVoucher, NewDocument),
            new VatReturnViewModel(workspace),
            new ReportsViewModel(workspace, OpenVoucher),
            new AccountsViewModel(workspace),
            new PeriodsViewModel(workspace),
            new BackupViewModel(backups, restore),
            new CompanyViewModel(workspace, data, appearance),
        ];
        SelectedPage = Pages[0];
        workspace.TasksChanged += () => _ = reminders.UpdateAsync();
        _ = reminders.UpdateAsync();
    }

    public DataInfo Data { get; }

    public HostSystem Host { get; }

    /// <summary>macOS 從選單列開啟「關於」，Windows 沒有選單列。</summary>
    public bool HasAboutLink => Host == HostSystem.Windows;

    public string CustomLocationNotice => DataInfo.CustomLocationNotice;

    public IReadOnlyList<PageViewModel> Pages { get; }

    [ObservableProperty]
    public partial PageViewModel SelectedPage { get; set; }

    /// <summary>從申報引導前往操作的頁面，並選好期別。</summary>
    private void Open(GuidePage page, string period)
    {
        switch (page)
        {
            case GuidePage.Documents:
                var documents = Pages.OfType<DocumentsViewModel>().Single();
                documents.ShowPeriod(period);
                SelectedPage = documents;
                break;
            case GuidePage.VatReturn:
                var vatReturn = Pages.OfType<VatReturnViewModel>().Single();
                vatReturn.ShowPeriod(period);
                SelectedPage = vatReturn;
                break;
            case GuidePage.Periods:
                SelectedPage = Pages.OfType<PeriodsViewModel>().Single();
                break;
        }
    }

    /// <summary>背景的備份完成或失敗後更新畫面。</summary>
    public void RefreshBackup()
    {
        Pages.OfType<HomeViewModel>().Single().RefreshBackup();
        Pages.OfType<BackupViewModel>().Single().RefreshStatus();
    }

    public void ShowRestored(string message)
    {
        var page = Pages.OfType<BackupViewModel>().Single();
        SelectedPage = page;
        page.ShowRestored(message);
    }

    private void OpenReport(ReportRequest request)
    {
        var reports = Pages.OfType<ReportsViewModel>().Single();
        reports.ShowReport(request);
        SelectedPage = reports;
    }

    /// <summary>從報表開啟傳票。傳票頁有沒存檔的內容時會失敗，並留在報表頁。</summary>
    private void OpenVoucher(string id)
    {
        var vouchers = Pages.OfType<VouchersViewModel>().Single();
        vouchers.ShowVoucher(id);
        SelectedPage = vouchers;
    }

    /// <summary>由 PayPal 收款新增憑證。憑證頁有沒存檔的內容時會失敗，並留在 PayPal 頁。</summary>
    private void NewDocument(DocumentInput input)
    {
        var documents = Pages.OfType<DocumentsViewModel>().Single();
        documents.NewFrom(input);
        SelectedPage = documents;
    }

    partial void OnSelectedPageChanged(PageViewModel value)
    {
        value.ClearMessages();
        value.Refresh();
    }
}
