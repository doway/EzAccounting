using EzAccounting.Application;

namespace EzAccounting.Desktop;

public sealed record ImportTotalRow(string Name, string Count, string Amount, string Tax);

public sealed record ImportRowDisplay(ImportRow Row)
{
    public string Heading => $"第 {Row.LineNumber} 列　{Row.StatusName}";

    public string Summary => string.Join(' ', new[] { Row.DirectionName, Row.Number, Row.Counterpart }.Where(text => text.Length > 0));

    public string Amounts => Row.DirectionName.Length == 0 ? "" : $"{InputText.Of(Row.Amount)}　稅 {InputText.Of(Row.Tax)}";
}

/// <summary>匯入前的預覽。確認之前不會寫入任何資料。</summary>
public sealed class ImportViewModel(ImportPreview preview)
{
    public ImportPreview Preview { get; } = preview;

    public IReadOnlyList<ImportTotalRow> Totals { get; } =
        [.. preview.Totals.Select(total => new ImportTotalRow(total.Name, $"{total.Count}", InputText.Of(total.Amount), InputText.Of(total.Tax)))];

    public IReadOnlyList<ImportRowDisplay> Rows { get; } = [.. preview.Rows.Select(row => new ImportRowDisplay(row))];

    public string Summary
    {
        get
        {
            (ImportStatus Status, string Text)[] parts =
            [
                (ImportStatus.New, "新增 {0} 筆"), (ImportStatus.Existing, "已存在 {0} 筆（不會重複匯入）"),
                (ImportStatus.Removed, "曾經移除 {0} 筆（不匯入）"), (ImportStatus.Problem, "有問題 {0} 筆（不匯入，請看下方原因）"),
            ];
            return string.Join('\n', parts.Where(part => part.Status == ImportStatus.New || Preview.CountOf(part.Status) > 0)
                .Select(part => string.Format(part.Text, Preview.CountOf(part.Status))));
        }
    }

    public bool CanImport => Preview.NewCount > 0;

    public string ImportText => $"匯入 {Preview.NewCount} 筆";
}
