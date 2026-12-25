using System.Globalization;
using System.Text;

namespace EzAccounting.Application;

/// <summary>把報表存成檔案。</summary>
public static class ReportFile
{
    /// <summary>
    /// CSV：UTF-8 含 BOM、CRLF 換行（RFC 4180）。Excel 要有 BOM 才會正確辨識中文。
    /// 金額不加千分位，試算表軟體才能計算。
    /// </summary>
    public static byte[] Csv(Report report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var text = new StringBuilder();
        foreach (var line in new[] { report.CompanyName, report.Title, report.PeriodText, Report.UnitText })
        {
            Append([Text(line)]);
        }

        Append([]);
        Append(report.Columns.Select(column => Text(column.Name)));
        foreach (var row in report.Rows)
        {
            Append(row.Cells.Select(cell => cell.Amount is { } amount ? amount.ToString("0.##", CultureInfo.InvariantCulture) : Text(cell.Text)));
        }

        Append([]);
        foreach (var note in report.Imbalance is { } imbalance ? [imbalance, .. report.Notes] : report.Notes)
        {
            Append([Text(note)]);
        }

        return [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text.ToString())];

        void Append(IEnumerable<string> fields) => text.AppendJoin(',', fields).Append("\r\n");
    }

    /// <summary>寫到使用者選擇的位置；同名的檔案已由系統的存檔視窗確認過要取代。</summary>
    public static void Save(string path, byte[] content)
    {
        try
        {
            OutputFile.Replace(path, content);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new UserErrorException("無法匯出報表。請確認資料夾可以寫入、磁碟空間足夠，而且檔案沒有被其他程式開啟。", exception);
        }
    }

    /// <summary>匯入的廠商名稱等文字可能以 = 開頭，加上單引號，避免試算表軟體當成公式執行。</summary>
    private static string Text(string value)
    {
        var safe = value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + value : value;
        return safe.AsSpan().ContainsAny(",\"\r\n") ? $"\"{safe.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : safe;
    }
}
