using CommunityToolkit.Mvvm.ComponentModel;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>PayPal 明細的匯入預覽。檔案無法判斷的格式由使用者選擇後，重新預覽。</summary>
public sealed partial class PayPalImportViewModel : ObservableObject
{
    private readonly PayPalService _service;
    private readonly string _path;

    public PayPalImportViewModel(PayPalService service, string path)
    {
        (_service, _path) = (service, path);
        Preview = service.PreviewImport(path);

        // 選擇之後選項仍要留著，才能改選
        (HasDateOrder, HasTimeZone) = (Preview.NeedsDateOrder, Preview.UnknownTimeZones.Count > 0);
        TimeZoneLabel = $"檔案的時區「{string.Join('、', Preview.UnknownTimeZones)}」是指";
    }

    public static IReadOnlyList<Choice> DateOrders => PayPalService.DateOrders;

    public static IReadOnlyList<Choice> TimeZones => PayPalService.TimeZones;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary), nameof(CanImport), nameof(ImportText), nameof(NoteText))]
    public partial PayPalImportPreview Preview { get; private set; }

    /// <summary>重新讀取檔案失敗的原因，例如檔案已經移走。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanImport))]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    public partial Choice? DateOrder { get; set; }

    [ObservableProperty]
    public partial Choice? TimeZone { get; set; }

    public bool HasDateOrder { get; }

    public bool HasTimeZone { get; }

    public string TimeZoneLabel { get; }

    public string Summary
    {
        get
        {
            if (Preview.NeedsChoice)
            {
                return "檔案的日期或時區無法確定，請先選擇。";
            }

            (PayPalImportStatus Status, string Text)[] parts =
            [
                (PayPalImportStatus.New, "新增 {0} 筆"), (PayPalImportStatus.Existing, "已存在 {0} 筆（不會重複匯入）"),
                (PayPalImportStatus.Skipped, "不匯入 {0} 筆（還沒完成或不影響餘額）"), (PayPalImportStatus.Problem, "有問題 {0} 筆（不匯入，請看下方原因）"),
            ];
            return string.Join('\n', parts.Where(part => part.Status == PayPalImportStatus.New || Preview.CountOf(part.Status) > 0)
                .Select(part => string.Format(part.Text, Preview.CountOf(part.Status))));
        }
    }

    public string? NoteText => Preview.Notes.Count > 0 ? string.Join('\n', Preview.Notes) : null;

    public bool CanImport => Error is null && Preview.NewCount > 0;

    public string ImportText => $"匯入 {Preview.NewCount} 筆";

    partial void OnDateOrderChanged(Choice? value) => Reload();

    partial void OnTimeZoneChanged(Choice? value) => Reload();

    /// <summary>由選單觸發，錯誤要在這裡處理。沿用舊的預覽會和選擇的格式不同，因此不能匯入。</summary>
    private void Reload()
    {
        try
        {
            Preview = _service.PreviewImport(_path, DateOrder?.Code ?? "", TimeZone?.Code ?? "");
            Error = null;
        }
        catch (UserErrorException exception)
        {
            Error = exception.Message;
        }
    }
}
