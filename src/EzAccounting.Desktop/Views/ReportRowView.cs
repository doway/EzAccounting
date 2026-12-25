using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>畫面上的一列，包含整張表共用的欄寬。</summary>
public sealed record ReportLine(ReportTable Table, ReportRow Row, bool IsHeader = false)
{
    // 內容相同的列（例如兩個科目的期初餘額）仍是不同的列，選取時才不會混淆
    public bool Equals(ReportLine? other) => ReferenceEquals(this, other);

    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
}

/// <summary>報表在畫面上的排列。欄寬依內容決定，金額不會被截斷。</summary>
public sealed class ReportTable
{
    private const double MinTextWidth = 150;
    private const double CellGap = 12;

    /// <summary>欄名更長時換行，例如兩個月份會排成兩行。</summary>
    private const double MaxHeaderWidth = 80;

    private ReportTable(Report report, IReadOnlyList<double?> widths)
    {
        (Report, Widths) = (report, widths);
        MinWidth = widths.Sum(width => width ?? MinTextWidth) + ReportRowView.SidePadding;
        Header = new ReportLine(this, new ReportRow(ReportRowStyle.Heading, [.. report.Columns.Select(column => new ReportCell(column.Name))]), IsHeader: true);
        Lines = [.. report.Rows.Select(row => new ReportLine(this, row))];
    }

    public Report Report { get; }

    /// <summary>每一欄的寬度；null 代表使用剩下的空間。</summary>
    public IReadOnlyList<double?> Widths { get; }

    /// <summary>視窗更窄時要左右捲動。</summary>
    public double MinWidth { get; }

    public ReportLine Header { get; }

    public List<ReportLine> Lines { get; }

    public static ReportTable Create(Report report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return new ReportTable(report, [.. report.Columns.Select((column, index) => column.Kind == ReportColumnKind.Text ? (double?)null : Width(report, index))]);
    }

    /// <summary>只量字數最多的幾個，不必量每一列。</summary>
    private static double Width(Report report, int column)
    {
        var texts = report.Rows.Select(row => row.Cells[column].Text).Distinct().OrderByDescending(text => text.Length).Take(20);
        return Math.Ceiling(Math.Max(Math.Min(MaxHeaderWidth, Measure(report.Columns[column].Name)), texts.Select(Measure).DefaultIfEmpty(0).Max())) + CellGap;
    }

    private static double Measure(string text)
    {
        using var layout = new TextLayout(text, new Typeface(ReportRowView.Font, weight: FontWeight.SemiBold), ReportRowView.TextSize, null);
        return layout.Width;
    }
}

/// <summary>報表的一列。清單捲動時會重複使用，所以每次換資料都重新建立內容。</summary>
public sealed class ReportRowView : Grid
{
    internal const double TextSize = 13;

    /// <summary>左右留白，右側較寬以避開捲軸。</summary>
    internal const double SidePadding = 24;

    /// <summary>和 App.axaml 的視窗字型相同，量出來的寬度才會正確。</summary>
    internal static readonly FontFamily Font = new("PingFang TC, Microsoft JhengHei UI, $Default");

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Children.Clear();
        ColumnDefinitions.Clear();
        if (DataContext is not ReportLine line)
        {
            return;
        }

        var (row, table) = (line.Row, line.Table);
        if (line.IsHeader || row.Style is ReportRowStyle.Subtotal or ReportRowStyle.Total)
        {
            var rule = new Border { BorderThickness = line.IsHeader ? new Thickness(0, 0, 0, 1) : new Thickness(0, row.Style == ReportRowStyle.Total ? 2 : 1, 0, 0) };
            rule[!Border.BorderBrushProperty] = new DynamicResourceExtension("SystemControlForegroundBaseLowBrush");
            SetColumnSpan(rule, table.Widths.Count);
            Children.Add(rule);
        }

        for (var i = 0; i < table.Widths.Count; i++)
        {
            ColumnDefinitions.Add(new ColumnDefinition(table.Widths[i] is { } width ? new GridLength(width) : GridLength.Star));
            if (row.Cells[i].Text.Length == 0)
            {
                continue;
            }

            var isAmount = table.Report.Columns[i].Kind == ReportColumnKind.Amount;
            var text = new TextBlock
            {
                Text = row.Cells[i].Text,
                FontSize = TextSize,
                FontWeight = row.Style == ReportRowStyle.Normal ? FontWeight.Normal : FontWeight.SemiBold,
                TextWrapping = isAmount && !line.IsHeader ? TextWrapping.NoWrap : TextWrapping.Wrap,
                TextAlignment = isAmount ? TextAlignment.Right : TextAlignment.Left,
                VerticalAlignment = line.IsHeader ? VerticalAlignment.Bottom : VerticalAlignment.Top,
                Margin = new Thickness(i == 0 && table.Report.IsIndented(row) ? 16 : 0, 3, isAmount ? 0 : 8, 3),
            };
            SetColumn(text, i);
            Children.Add(text);
        }
    }
}
