using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using EzAccounting.Core;

namespace EzAccounting.Application;

internal enum PayPalDateOrder
{
    MonthFirst,
    DayFirst,
}

/// <summary>檔案內容無法確定、由使用者選擇的設定。</summary>
/// <param name="TimeZone">不認得的時區要當成哪一個，例如 Asia/Taipei。</param>
internal sealed record PayPalFileOptions(PayPalDateOrder? DateOrder = null, string? TimeZone = null);

internal enum PayPalRowStatus
{
    Importable,

    /// <summary>不需要匯入，例如還沒完成。</summary>
    Skipped,
    Problem,
}

/// <param name="Message">略過或有問題的原因，或匯入時的提醒；沒有時為空字串。</param>
internal sealed record PayPalRow(
    int LineNumber, PayPalRowStatus Status, string TimeText, string TypeName, string Name, string CurrencyCode, PayPalTransaction? Transaction, string Message);

/// <summary>
/// PayPal 的 Activity Download 明細（CSV 或 TAB）。依欄位名稱對應，不依位置。
/// 日期、時區與數字格式由整份檔案判斷；無法確定時請使用者選擇，不猜測。
/// </summary>
/// <param name="NeedsDateOrder">無法判斷 3/5 是 3 月 5 日或 5 月 3 日。</param>
/// <param name="UnknownTimeZones">不認得的時區。</param>
internal sealed partial record PayPalFile(IReadOnlyList<PayPalRow> Rows, bool NeedsDateOrder, IReadOnlyList<string> UnknownTimeZones, bool HasEventCodes)
{
    private const string HowTo = "請把 PayPal 網站切換成英文，再到 Reports 的 Activity download 重新下載 CSV，並直接使用下載的檔案。";

    private static readonly string[] Required =
        ["Date", "Time", "TimeZone", "Name", "Type", "Status", "Currency", "Gross", "Fee", "Net", "Transaction ID", "Reference Txn ID", "Balance", "Balance Impact"];

    // 官方文件列出的狀態。退款與撤銷是另外一列，原本的付款仍然有入帳
    private static readonly string[] Settled = ["reversed", "refunded", "partially refunded"];
    private static readonly string[] Unfinished = ["pending", "processing", "created", "active", "unverified"];
    private static readonly string[] Failed = ["denied", "expired", "voided", "canceled", "cancelled", "error"];

    private static readonly string[] TimeFormats = ["H:mm:ss", "H:mm", "h:mm:ss tt", "h:mm tt"];

    /// <exception cref="UserErrorException">不是 PayPal 的明細、缺少欄位，或數字格式看不懂。</exception>
    public static PayPalFile Parse(byte[] content, PayPalFileOptions options, DateTimeOffset now)
    {
        var (columns, records) = ReadTable(Decode(content));
        var raws = records.Select(record => new Raw(record.Line, record.Fields, columns)).ToList();
        var hasCodes = columns.ContainsKey(Key("Transaction Event Code"));

        // 先決定哪些列需要匯入，格式只由這些列判斷
        var results = raws.ToDictionary(raw => raw, Screen);
        var needed = raws.Where(raw => results[raw] is null).ToList();
        var order = DateOrder(raws) ?? options.DateOrder;
        var zones = needed.Select(raw => raw["TimeZone"]).Distinct().ToDictionary(text => text, text => ZoneOf(text) ?? (options.TimeZone is { } id ? ZoneOf(id) : null));
        var unknownZones = zones.Where(pair => pair.Value is null).Select(pair => pair.Key).ToList();
        if (order is null || unknownZones.Count > 0)
        {
            return new PayPalFile([], order is null, unknownZones, hasCodes);
        }

        var separator = DecimalSeparator(needed);
        var seen = new HashSet<(string, string, bool)>();
        return new PayPalFile(
            [
                .. raws.Select(raw =>
                {
                    var row = results[raw] ?? Convert(raw, order.Value, zones[raw["TimeZone"]]!, separator, now);
                    return row.Transaction is { } item && !seen.Add((item.Code, item.Currency.Code, item.IsInflow))
                        ? row with { Status = PayPalRowStatus.Problem, Transaction = null, Message = "檔案中有相同編號、幣別與方向的交易，無法判斷是不是重複。" }
                        : row;
                }),
            ],
            NeedsDateOrder: false, [], hasCodes);
    }

    /// <returns>不必解析內容就能決定的結果；需要匯入時為 null。</returns>
    private static PayPalRow? Screen(Raw raw)
    {
        var status = raw["Status"].ToLowerInvariant();
        return raw["Balance Impact"].Equals("Memo", StringComparison.OrdinalIgnoreCase) ? raw.ToRow(PayPalRowStatus.Skipped, "不影響餘額（Memo）。")
            : Unfinished.Contains(status) ? raw.ToRow(PayPalRowStatus.Skipped, $"還沒完成（{raw["Status"]}），完成後再匯入一次。")
            : Failed.Contains(status) ? raw.ToRow(PayPalRowStatus.Skipped, $"沒有成立（{raw["Status"]}）。")
            : status != "completed" && !Settled.Contains(status) ? raw.ToRow(PayPalRowStatus.Problem, $"不認得的狀態「{raw["Status"]}」，請到 PayPal 確認這筆交易。")
            : !Currency.All.Any(currency => currency.Code == raw["Currency"]) ? raw.ToRow(PayPalRowStatus.Problem, $"還不支援的幣別「{raw["Currency"]}」。")
            : raw["Transaction ID"].Length == 0 ? raw.ToRow(PayPalRowStatus.Problem, "沒有交易編號。")
            : null;
    }

    private static PayPalRow Convert(Raw raw, PayPalDateOrder order, TimeZoneInfo zone, char separator, DateTimeOffset now)
    {
        var currency = Currency.FromCode(raw["Currency"]);
        if (ParseDate(raw["Date"], order) is not { } date || ParseTime(raw["Time"]) is not { } time)
        {
            return raw.ToRow(PayPalRowStatus.Problem, "日期或時間看不懂。");
        }

        var local = date.ToDateTime(time);
        var occurredAt = new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
        var (gross, fee, net) = (Number(raw["Gross"])!.Value, Number(raw["Fee"]) ?? 0, Number(raw["Net"])!.Value);
        var impact = raw["Balance Impact"].ToLowerInvariant();
        var problem = occurredAt > now.AddDays(1) ? "日期晚於今天，請確認日期的順序。"
            : gross == 0 && fee != 0 ? "總額是 0 但有手續費，還不支援。"
            : gross + fee != net ? "總額加上手續費不等於淨額。"
            : (impact == "credit" && net < 0) || (impact == "debit" && net > 0) ? "Balance Impact 和金額的正負不同。"
            : null;
        if (problem is not null)
        {
            return raw.ToRow(PayPalRowStatus.Problem, problem);
        }

        if (gross == 0)
        {
            return raw.ToRow(PayPalRowStatus.Skipped, "金額是 0。");
        }

        var transaction = new PayPalTransaction
        {
            Code = raw["Transaction ID"],
            ReferenceCode = raw["Reference Txn ID"],
            Currency = currency,
            Gross = gross,
            Fee = fee,
            Balance = Number(raw["Balance"]),
            OccurredAt = occurredAt,
            TypeName = raw["Type"],
            EventCode = raw["Transaction Event Code"].ToUpperInvariant(),
            CounterpartName = raw["Name"],
            InvoiceNumber = raw["Invoice Number"],
        };
        var note = Settled.Contains(raw["Status"].ToLowerInvariant()) ? $"狀態是 {raw["Status"]}，退款或撤銷應該在另外一列。" : "";
        return raw.ToRow(PayPalRowStatus.Importable, note) with { Transaction = transaction with { Kind = PayPalTypes.Classify(transaction) } };

        decimal? Number(string text) => text.Length == 0 ? null : ParseNumber(text, separator, currency.DecimalPlaces);
    }

    private static string Decode(byte[] content)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException exception)
        {
            throw new UserErrorException("檔案不是 UTF-8 編碼，可能用其他程式另存過。" + HowTo, exception);
        }
    }

    /// <summary>分隔字元不一定是逗號，選擇能認出最多欄位的一種。</summary>
    private static (Dictionary<string, int> Columns, List<(int Line, List<string> Fields)> Records) ReadTable(string text)
    {
        var (columns, delimiter) = new[] { ',', '\t', ';' }.Select(delimiter => (Columns: Header(delimiter), delimiter))
            .MaxBy(item => Required.Count(name => item.Columns.ContainsKey(Key(name))));
        var missing = Required.Where(name => !columns.ContainsKey(Key(name))).ToList();
        if (missing.Count > Required.Length / 2)
        {
            throw new UserErrorException("這不是 PayPal 的交易明細，或不是英文版。" + HowTo);
        }

        if (missing.Count > 0)
        {
            throw new UserErrorException($"檔案缺少欄位：{string.Join("、", missing)}。請在下載頁面的 Customize report fields 勾選後重新下載。");
        }

        return (columns, [.. Records(text, delimiter).Skip(1)]);

        Dictionary<string, int> Header(char delimiter) => (Records(text, delimiter).FirstOrDefault().Fields ?? [])
            .Select((name, index) => (Key: Key(name), index)).Where(item => item.Key.Length > 0).DistinctBy(item => item.Key).ToDictionary(item => item.Key, item => item.index);
    }

    /// <summary>欄位名稱的空白與大小寫曾經改變過。</summary>
    private static string Key(string name) => string.Concat(name.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();

    /// <summary>雙引號內可以有分隔字元、換行，以及用兩個雙引號表示的雙引號。</summary>
    private static IEnumerable<(int Line, List<string> Fields)> Records(string text, char delimiter)
    {
        var (line, start, quoted) = (1, 1, false);
        var fields = new List<string>();
        var field = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            line += c == '\n' ? 1 : 0;
            if (quoted)
            {
                if (c != '"')
                {
                    field.Append(c);
                }
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append(c);
                    i++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"' && string.IsNullOrWhiteSpace(field.ToString()))
            {
                field.Clear();
                quoted = true;
            }
            else if (c == delimiter)
            {
                EndField();
            }
            else if (c == '\n')
            {
                EndField();
                if (fields.Any(value => value.Length > 0))
                {
                    yield return (start, fields);
                }

                (fields, start) = ([], line);
            }
            else
            {
                field.Append(c);
            }
        }

        if (quoted)
        {
            throw new UserErrorException($"第 {start} 列的雙引號沒有結束，檔案可能不完整，請重新下載。");
        }

        EndField();
        if (fields.Any(value => value.Length > 0))
        {
            yield return (start, fields);
        }

        void EndField()
        {
            fields.Add(field.ToString().Trim());
            field.Clear();
        }
    }

    /// <returns>無法確定時為 null。</returns>
    private static PayPalDateOrder? DateOrder(List<Raw> raws)
    {
        var parts = raws.Select(raw => DateParts(raw["Date"])).OfType<int[]>().ToList();
        var (dayFirst, monthFirst) = (parts.Any(part => part[0] is > 12 and < 1000), parts.Any(part => part[0] <= 12 && part[1] > 12));
        return dayFirst && monthFirst ? throw new UserErrorException("檔案裡的日期順序不一致，請重新下載，不要把不同的檔案合併。")
            : dayFirst ? PayPalDateOrder.DayFirst
            : monthFirst ? PayPalDateOrder.MonthFirst

            // 都是年份在前，或沒有任何日期時，用不到這個設定
            : parts.All(part => part[0] >= 1000) ? PayPalDateOrder.MonthFirst
            : null;
    }

    private static int[]? DateParts(string text) => DatePattern().Match(text) is { Success: true } match
        ? [.. match.Groups.Values.Skip(1).Select(group => int.Parse(group.ValueSpan, CultureInfo.InvariantCulture))] : null;

    private static DateOnly? ParseDate(string text, PayPalDateOrder order)
    {
        if (DateParts(text) is not { } part)
        {
            return null;
        }

        var (year, month, day) = part[0] >= 1000 ? (part[0], part[1], part[2]) : order == PayPalDateOrder.MonthFirst ? (part[2], part[0], part[1]) : (part[2], part[1], part[0]);
        return year is >= 1998 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day) : null;
    }

    private static TimeOnly? ParseTime(string text) =>
        TimeOnly.TryParseExact(text, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    /// <summary>縮寫只接受沒有歧義的；例如 CST 可能是美國中部或台灣。</summary>
    private static TimeZoneInfo? ZoneOf(string text)
    {
        var offset = text.ToUpperInvariant() switch
        {
            "PST" => -8 * 60,
            "PDT" => -7 * 60,
            "GMT" or "UTC" => 0,
            _ when OffsetPattern().Match(text) is { Success: true } match => (match.Groups[1].Value == "-" ? -1 : 1)
                * ((int.Parse(match.Groups[2].ValueSpan, CultureInfo.InvariantCulture) * 60) + (match.Groups[3].Success ? int.Parse(match.Groups[3].ValueSpan, CultureInfo.InvariantCulture) : 0)),
            _ => (int?)null,
        };
        return offset is { } minutes ? Math.Abs(minutes) <= 14 * 60 ? TimeZoneInfo.CreateCustomTimeZone(text, TimeSpan.FromMinutes(minutes), null, null) : null
            : text.Contains('/', StringComparison.Ordinal) && TimeZoneInfo.TryFindSystemTimeZoneById(text, out var zone) ? zone
            : null;
    }

    /// <summary>1,234.56 或 1.234,56。必須整份檔案都符合其中一種。</summary>
    private static char DecimalSeparator(List<Raw> raws)
    {
        var failures = new[] { '.', ',' }.Select(separator => (separator, Line: raws.FirstOrDefault(raw => !IsReadable(raw, separator))?.Line)).ToList();
        return failures.Any(item => item.Line is null) ? failures.First(item => item.Line is null).separator
            : throw new UserErrorException($"第 {failures.Max(item => item.Line)} 列的金額看不懂，因此沒有讀取任何資料。" + HowTo);

        static bool IsReadable(Raw raw, char separator)
        {
            var places = Currency.FromCode(raw["Currency"]).DecimalPlaces;
            return ParseNumber(raw["Gross"], separator, places) is not null && ParseNumber(raw["Net"], separator, places) is not null
                && new[] { raw["Fee"], raw["Balance"] }.All(text => text.Length == 0 || ParseNumber(text, separator, places) is not null);
        }
    }

    /// <summary>小數位數不能超過這個幣別的位數，因此 1,234 不會被誤認成 1.234。</summary>
    private static decimal? ParseNumber(string text, char separator, int places)
    {
        var match = (separator == '.' ? DotNumber() : CommaNumber()).Match(string.Concat(text.Where(c => !char.IsWhiteSpace(c))).Replace('\u2212', '-'));
        var fraction = match.Groups["fraction"].Value;
        return !match.Success || (places == 0 ? fraction.Length > 2 || fraction.Any(c => c != '0') : fraction.Length > places) ? null
            : decimal.Parse($"{match.Groups["sign"]}{string.Concat(match.Groups["whole"].Value.Where(char.IsAsciiDigit))}.{fraction}0", NumberStyles.Number, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^(\d{1,4})[/.\-](\d{1,2})[/.\-](\d{1,4})$")]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"^(?:GMT|UTC)\s*([+-])(\d{1,2})(?::?(\d{2}))?$", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetPattern();

    [GeneratedRegex(@"^(?<sign>-?)(?<whole>\d{1,12}|\d{1,3}(?:,\d{3}){1,3})(?:\.(?<fraction>\d+))?$")]
    private static partial Regex DotNumber();

    [GeneratedRegex(@"^(?<sign>-?)(?<whole>\d{1,12}|\d{1,3}(?:\.\d{3}){1,3})(?:,(?<fraction>\d+))?$")]
    private static partial Regex CommaNumber();

    /// <summary>還沒解析的一列。</summary>
    private sealed record Raw(int Line, List<string> Fields, Dictionary<string, int> Columns)
    {
        /// <summary>沒有這一欄或沒有內容時為空字串。</summary>
        public string this[string name] => Columns.TryGetValue(Key(name), out var index) && index < Fields.Count ? Fields[index] : "";

        public PayPalRow ToRow(PayPalRowStatus status, string message) =>
            new(Line, status, $"{this["Date"]} {this["Time"]}".Trim(), this["Type"], this["Name"], this["Currency"], null, message);
    }
}
