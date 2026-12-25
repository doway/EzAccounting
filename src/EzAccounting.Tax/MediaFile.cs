using System.Globalization;
using System.Text;
using EzAccounting.Core;

namespace EzAccounting.Tax;

/// <summary>媒體申報檔的一列。<see cref="Document"/> 與 <see cref="Problem"/> 剛好一個有值。</summary>
/// <param name="CompanyTaxId">這一列所屬營業人的統一編號：進項是買方，銷項是賣方。</param>
/// <param name="RegistrationNumber">申報營業人的稅籍編號。</param>
public sealed record MediaRow(int LineNumber, TaxDocument? Document, string CompanyTaxId, string RegistrationNumber, string? Problem);

/// <summary>營業稅營業人進銷項資料檔（.TXT），每列 81 bytes。格式見 docs/vat-filing/README.md。</summary>
public static class MediaFile
{
    private const int RowLength = 81;

    public static IReadOnlyList<MediaRow> Parse(ReadOnlySpan<byte> content)
    {
        // 規定只有 ASCII；用 Latin1 解碼可以保持一個 byte 一個字元，長度才不會算錯
        var lines = Encoding.Latin1.GetString(content).Split('\n');
        var rows = new List<MediaRow>();
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (line.Trim(' ', '\u001a').Length > 0)
            {
                rows.Add(ParseRow(i + 1, line));
            }
        }

        return rows;
    }

    /// <param name="documents">依寫入順序；不列入進銷項檔的種類會略過。</param>
    /// <returns>每列以 CRLF 結尾；沒有憑證時為空。</returns>
    public static byte[] Write(IEnumerable<TaxDocument> documents, string companyTaxId, string registrationNumber)
    {
        var content = new StringBuilder();
        var sequence = 0;
        foreach (var document in documents.Where(document => document.Type.IsInMediaFile))
        {
            var row = Row(document, ++sequence, companyTaxId, registrationNumber);
            if (row.Length != RowLength || !row.All(char.IsAscii))
            {
                throw new ArgumentException($"憑證 {document.Number} 無法寫入進銷項檔。", nameof(documents));
            }

            content.Append(row).Append("\r\n");
        }

        return Encoding.ASCII.GetBytes(content.ToString());
    }

    private static string Row(TaxDocument document, int sequence, string companyTaxId, string registrationNumber)
    {
        var counterpart = (document.NumberEnd ?? document.CounterpartTaxId ?? "").PadRight(8);
        var (buyer, seller) = document.Type.IsPurchase ? (companyTaxId, counterpart) : (counterpart, companyTaxId);
        var treatment = document.Treatment switch
        {
            TaxTreatment.Taxable => '1',
            TaxTreatment.ZeroRated => '2',
            TaxTreatment.Exempt => '3',
            TaxTreatment.Void => 'F',
            TaxTreatment.Unused => 'D',
            _ => throw new ArgumentOutOfRangeException(nameof(document), document.Treatment, null),
        };
        var deduction = !document.Type.IsPurchase ? ' ' : (document.NonDeductible is null, document.IsFixedAsset) switch
        {
            (true, false) => '1',
            (true, true) => '2',
            (false, false) => '3',
            (false, true) => '4',
        };
        var mark = document.NumberEnd is null ? ' ' : 'A';
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{document.Type.Code}{registrationNumber}{sequence:0000000}{RocMonth.Format(document.Month)}{buyer}{seller}{document.Number,-10}{document.Amount:000000000000}{treatment}{document.Tax:0000000000}{deduction}      {mark}{document.Customs ?? " "}");
    }

    private static MediaRow ParseRow(int lineNumber, string line)
    {
        if (line.Length != RowLength)
        {
            return Rejected($"長度應為 {RowLength} 個字元，實際是 {line.Length} 個。");
        }

        // 位置與文件相同，從 1 開始
        string Field(int from, int to) => line[(from - 1)..to];
        var registration = Field(3, 11).Trim();
        if (DocumentType.Find(Field(1, 2)) is not { IsInMediaFile: true } type)
        {
            return Rejected($"還不支援格式代號 {Field(1, 2)}，請在官方申報軟體登錄。");
        }

        var mark = line[79];
        if (Field(79, 79) != " " || mark is not (' ' or 'A') || (mark == 'A' && type.IsPurchase))
        {
            return Rejected("還不支援特種稅額、進項彙加或分攤的資料，請在官方申報軟體登錄。");
        }

        if (RocMonth.TryParse(Field(19, 23)) is not { } month)
        {
            return Rejected($"資料所屬年月「{Field(19, 23)}」不正確。");
        }

        if (!TryNumber(Field(50, 61), out var amount) || !TryNumber(Field(63, 72), out var tax))
        {
            return Rejected("銷售額或稅額不是數字。");
        }

        TaxTreatment? treatment = line[61] switch
        {
            '1' => TaxTreatment.Taxable,
            '2' => TaxTreatment.ZeroRated,
            '3' => TaxTreatment.Exempt,
            'F' => TaxTreatment.Void,
            'D' => TaxTreatment.Unused,
            _ => null,
        };
        if (treatment is not { } validTreatment)
        {
            return Rejected($"課稅別「{line[61]}」不正確。");
        }

        var deduction = line[72];
        if (type.IsPurchase ? deduction is not (>= '1' and <= '4') : deduction != ' ')
        {
            return Rejected($"扣抵代號「{deduction}」不正確。");
        }

        var (buyer, seller) = (Field(24, 31).Trim(), Field(32, 39).Trim());
        var counterpart = type.IsPurchase ? seller : mark == 'A' ? "" : buyer;
        var document = new TaxDocument
        {
            Type = type,
            Number = Field(40, 49).Trim(),
            NumberEnd = mark == 'A' ? buyer : null,
            Month = month,
            FilingPeriod = FilingPeriods.Of(month),
            CounterpartTaxId = counterpart.Length == 0 ? null : counterpart,
            Amount = amount,
            Tax = tax,
            Treatment = validTreatment,
            Customs = line[80] == ' ' ? null : line[80].ToString(),
            IsFixedAsset = deduction is '2' or '4',
            NonDeductible = deduction is not ('3' or '4') ? null
                : validTreatment == TaxTreatment.Taxable ? NonDeductibleReason.Unspecified : NonDeductibleReason.NoInputTax,
        };
        return new MediaRow(lineNumber, document, type.IsPurchase ? buyer : seller, registration, null);

        MediaRow Rejected(string problem) => new(lineNumber, null, "", "", problem);
    }

    private static bool TryNumber(string text, out decimal number) =>
        decimal.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);
}
