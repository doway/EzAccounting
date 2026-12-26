using System.Globalization;
using EzAccounting.Core;
using EzAccounting.Data;
using EzAccounting.Tax;

namespace EzAccounting.Application;

/// <param name="Code">期別的最後一個月，例如 2026-10。</param>
public sealed record VatPeriodItem(string Code, string Name, string StatusName, bool IsFiled);

/// <summary>申報書的一列：金額與稅額各對應一個欄位代號，沒有時為 null。</summary>
/// <param name="Boxes">可以查詢來源憑證的欄位代號；不是由憑證組成時為空。</param>
public sealed record VatRow(string Name, int? AmountBox, decimal? Amount, int? TaxBox, decimal? Tax, IReadOnlyList<int> Boxes)
{
    public bool HasSources => Boxes.Count > 0;
}

public sealed record VatSection(string Name, IReadOnlyList<VatRow> Rows);

/// <param name="Amount">在這一欄的金額，減項為負數；含稅的憑證是單張換算的結果。</param>
/// <param name="Tax">在這一欄的稅額；沒有稅額欄時為 null。</param>
/// <param name="IsInclusive">憑證金額已含稅。申報書是全部加總後才換算，所以可能和各張合計差幾元。</param>
public sealed record VatSource(string DocumentId, string DateText, string Number, string Counterpart, decimal Amount, decimal? Tax, bool IsInclusive);

/// <summary>要在官方軟體的「固定資產退稅清單」登錄的一筆。</summary>
public sealed record RefundItem(string DateText, string Number, string Description, decimal Amount, decimal Tax);

/// <summary>一期申報書的內容與狀態。</summary>
/// <param name="Problems">必須修正才能產生申報檔。</param>
/// <param name="Warnings">不影響產生，但申報前要核對。</param>
/// <param name="CanEditCarriedForward">第一次申報的期別，可以手動填上期留抵。</param>
/// <param name="RefundItems">有退稅時，要在官方軟體登錄的固定資產。</param>
public sealed record VatReturnDetail(
    string Period, string Name, string StatusName, string DueText, decimal Payable, decimal Refund, decimal CarryForward,
    IReadOnlyList<VatSection> Sections, IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings, IReadOnlyList<RefundItem> RefundItems,
    decimal CarriedForward, bool CanEditCarriedForward, bool CanGenerate, bool CanMarkFiled, bool CanCancel, bool CanExport);

/// <summary>營業稅 401 的計算、申報檔與申報紀錄。只寫出檔案，不會上傳任何資料。</summary>
public sealed class VatReturnService
{
    private const int MaxFilerNameLength = 12;
    private const int MaxListed = 5;

    /// <summary>
    /// 固定資產的合計。負數代表折讓大於進項，官方規定有專用的寫法；
    /// 其他合計（21、22、44、45、48）的負數已通過官方軟體審核，這幾欄還沒有。
    /// </summary>
    private static readonly int[] UntestedNegativeBoxes = [46, 47, 49];

    private readonly Ledger _ledger;
    private readonly TimeProvider _timeProvider;
    private readonly Action _changed;

    /// <param name="changed">申報或取消後呼叫，用來重新安排提醒。</param>
    internal VatReturnService(Ledger ledger, TimeProvider timeProvider, Action changed)
    {
        _changed = changed;
        _ledger = ledger;
        _timeProvider = timeProvider;
    }

    public DateOnly Today => TaiwanDate.Today(_timeProvider);

    /// <summary>從帳務開始到現在的期別，由新到舊。</summary>
    public IReadOnlyList<VatPeriodItem> ListPeriods() => UserErrorException.Translate(() =>
    {
        var returns = _ledger.Returns.List();
        return Periods().Select(period =>
        {
            var latest = returns.LastOrDefault(item => item.Period == period);
            var filed = returns.Any(item => item.Period == period && item.Status == VatReturnStatus.Filed);
            return new VatPeriodItem(period.ToString(), FilingPeriods.Name(period), StatusName(period, filed ? VatReturnStatus.Filed : latest?.Status), filed);
        }).ToList();
    });

    /// <summary>預設要處理的期別：上次申報的下一期；還沒申報過時是最近結束的一期。</summary>
    public string DefaultPeriod() => UserErrorException.Translate(() =>
    {
        var periods = Periods();
        var filed = _ledger.Returns.FiledPeriods();
        var next = filed.Count > 0 ? FilingPeriods.NextOf(filed[^1]) : periods.FirstOrDefault(HasEnded, periods[^1]);
        return (next > periods[0] ? periods[0] : next).ToString();
    });

    /// <param name="carriedForward">手動填的上期留抵；null 或不能手動填時，使用系統帶入的金額。</param>
    public VatReturnDetail Get(string period, decimal? carriedForward = null) => UserErrorException.Translate(() =>
    {
        var month = AccountingMonth.Parse(period);
        var sources = _ledger.Returns.Sources(month);
        var isFiled = sources.Current?.Status == VatReturnStatus.Filed;
        var result = isFiled ? ReturnFile.Parse(sources.Current!.ReturnFile) : Calculate(month, sources, carriedForward);
        var problems = isFiled ? [] : Problems(month, sources, result[108]);
        var isGenerated = sources.Current?.Status == VatReturnStatus.Generated;
        var isCurrent = isGenerated && IsCurrent(month, sources, result);
        return new VatReturnDetail(
            period, FilingPeriods.Name(month),
            isGenerated && !isCurrent ? "產生申報檔後資料有變動，之前的檔案不能使用，請重新產生" : Status(month, sources.Current), DueText(month), result[111], result[114], result[115],
            Sections(result), problems, isFiled ? [] : Warnings(month, sources, result), RefundItems(sources.Documents, result),
            result[108], !isFiled && sources.LastFiled is null, !isFiled && problems.Count == 0, isCurrent,
            isFiled && sources.LastFiled?.Period == month, isFiled || isCurrent);
    });

    /// <summary>組成這些欄位的憑證。</summary>
    public IReadOnlyList<VatSource> Sources(string period, VatRow row) => UserErrorException.Translate(() =>
        _ledger.Returns.Sources(AccountingMonth.Parse(period)).Documents
            .Select(stored => (stored, Amounts: row.Boxes.Select(box => (Box: box, Value: VatReturn.ContributionOf(stored.Document, box))).ToList()))
            .Where(item => item.Amounts.Any(amount => amount.Value is not null))
            .Select(item => new VatSource(
                item.stored.Id.ToString(), DateText(item.stored.Document), DocumentService.NumberText(item.stored.Document), Counterpart(item.stored.Document),
                item.Amounts.Where(amount => amount.Box == row.AmountBox).Sum(amount => amount.Value ?? 0),
                row.TaxBox is null ? null : item.Amounts.Where(amount => amount.Box == row.TaxBox).Sum(amount => amount.Value ?? 0),
                VatReturn.IsAggregated(item.stored.Document)))
            .OrderBy(source => source.DateText, StringComparer.Ordinal).ThenBy(source => source.Number, StringComparer.Ordinal).ToList());

    /// <summary>產生兩個申報檔並保存內容，放進以民國年月命名的子資料夾。</summary>
    /// <returns>檔案所在的資料夾。</returns>
    /// <exception cref="UserErrorException">有必須修正的問題，或兩個檔案互相核對不符；沒有輸出任何檔案。</exception>
    public string Generate(string period, decimal? carriedForward, string folder) => UserErrorException.Translate(() =>
    {
        var month = AccountingMonth.Parse(period);
        var sources = _ledger.Returns.Sources(month);
        if (sources.Current?.Status == VatReturnStatus.Filed)
        {
            throw new AccountingException(AccountingError.ReturnFiled);
        }

        var result = Calculate(month, sources, carriedForward);
        if (Problems(month, sources, result[108]) is { Count: > 0 } problems)
        {
            throw new UserErrorException(string.Join('\n', problems));
        }

        var (mediaFile, returnFile) = Write(sources, result);
        if (ReturnCheck.Compare(mediaFile, returnFile, Documents(sources)) is { Count: > 0 } differences)
        {
            throw new UserErrorException("兩個申報檔的內容不一致，因此沒有輸出。請回報這個問題：\n" + string.Join('\n', differences));
        }

        var businessTaxId = sources.Company.BusinessTaxId!;
        _ledger.Returns.SaveGenerated(month, businessTaxId, mediaFile, returnFile);
        return Output(folder, month, businessTaxId, mediaFile, returnFile);
    });

    /// <summary>再次輸出最後一次產生的檔案；已申報時是申報當時的檔案。</summary>
    /// <returns>檔案所在的資料夾。</returns>
    /// <exception cref="UserErrorException">還沒申報，而且產生後資料有變動：舊檔案上傳後會報錯稅額。</exception>
    public string Export(string period, string folder) => UserErrorException.Translate(() =>
    {
        var month = AccountingMonth.Parse(period);
        var sources = _ledger.Returns.Sources(month);
        if (sources.Current is not { Status: not VatReturnStatus.Cancelled } stored)
        {
            throw new AccountingException(AccountingError.ReturnMissing);
        }

        if (stored.Status == VatReturnStatus.Generated && !IsCurrent(month, sources, Calculate(month, sources, carriedForward: null)))
        {
            throw new AccountingException(AccountingError.ReturnOutdated);
        }

        return Output(folder, month, stored.BusinessTaxId, stored.MediaFile, stored.ReturnFile);
    });

    /// <summary>記錄已在官方軟體完成申報：鎖住這一期的憑證，並產生結轉傳票。</summary>
    /// <param name="filedOn">申報日期。</param>
    public void MarkFiled(string period, DateOnly filedOn) => UserErrorException.Translate(() =>
    {
        var month = AccountingMonth.Parse(period);
        if (filedOn <= month.LastDay || filedOn > Today)
        {
            throw new UserErrorException("申報日期必須在這一期結束之後，而且不能晚於今天。");
        }

        // 會開啟自己的連線，所以要在交易開始前讀取
        var voucherDate = new DocumentDrafting(_ledger, _timeProvider).OpenDate(month.LastDay);
        _ledger.Returns.MarkFiled(month, filedOn, (sources, accountOf) =>
        {
            if (Unposted(sources) is > 0 and var count)
            {
                throw new UserErrorException($"還有 {count} 張憑證沒有過帳。請先到「憑證」頁分類並過帳，帳上的稅額才會和申報書相同。");
            }

            // 手動填的上期留抵只存在產生的檔案裡
            var carried = ReturnFile.Parse(sources.Current!.ReturnFile)[108];
            var result = Calculate(month, sources, carried);
            if (Problems(month, sources, result[108]) is { Count: > 0 } problems)
            {
                throw new UserErrorException(string.Join('\n', problems));
            }

            var (mediaFile, returnFile) = Write(sources, result);
            var lines = SettlementLines(sources, result, accountOf);
            return new ReturnFiling(mediaFile, returnFile, lines.Count == 0 ? null : new VoucherContent(
                VoucherKind.VatSettlement, voucherDate, $"結轉 {FilingPeriods.Name(month)}營業稅", lines));
        });
        _changed();
    });

    /// <summary>取消最近一期的申報紀錄，憑證可以再次更正。結轉傳票會沖銷，原紀錄仍保留。</summary>
    public void Cancel(string period) => UserErrorException.Translate(() =>
    {
        var drafting = new DocumentDrafting(_ledger, _timeProvider);
        _ledger.Returns.Cancel(AccountingMonth.Parse(period), voucher =>
            (drafting.OpenDate(voucher.Content.Date), $"沖銷 {voucher.Number}：{voucher.Content.Description}"));
        _changed();
    });

    private List<AccountingMonth> Periods()
    {
        var company = _ledger.Company.Find() ?? throw new UserErrorException("請先設定公司資料。");
        var periods = new List<AccountingMonth>();
        for (var period = FilingPeriods.Of(AccountingMonth.Of(Today)); period.LastDay >= company.OpenedOn; period = period.AddMonths(-2))
        {
            periods.Add(period);
        }

        return periods;
    }

    private bool HasEnded(AccountingMonth period) => period.LastDay < Today;

    private static List<TaxDocument> Documents(ReturnSources sources) => [.. sources.Documents.Select(stored => stored.Document)];

    private static int Unposted(ReturnSources sources) => sources.Documents.Count(stored => stored.Document.NeedsVoucher && !stored.IsPosted);

    private static VatReturn Calculate(AccountingMonth period, ReturnSources sources, decimal? carriedForward) =>
        VatReturn.Calculate(period, Documents(sources), CarriedForward(sources, carriedForward));

    /// <summary>申報過之後一律取自前一次的申報書；第一次則使用手動填的，或上次產生時填的。</summary>
    private static decimal CarriedForward(ReturnSources sources, decimal? manual) =>
        sources.LastFiled is { } last ? ReturnFile.Parse(last.ReturnFile)[115]
        : manual ?? (sources.Current is { } current ? ReturnFile.Parse(current.ReturnFile)[108] : 0);

    private static (byte[] MediaFile, byte[] ReturnFile) Write(ReturnSources sources, VatReturn result)
    {
        var filer = Filer(sources.Company);
        return (MediaFile.Write(Documents(sources), filer.BusinessTaxId, filer.RegistrationNumber), ReturnFile.Write(filer, result));
    }

    /// <summary>以目前的資料重新產生時，內容是否仍和保存的檔案相同。</summary>
    private bool IsCurrent(AccountingMonth period, ReturnSources sources, VatReturn result)
    {
        if (sources.Current is not { } stored || Problems(period, sources, result[108]).Count > 0)
        {
            return false;
        }

        var (mediaFile, returnFile) = Write(sources, result);
        return stored.MediaFile.AsSpan().SequenceEqual(mediaFile) && stored.ReturnFile.AsSpan().SequenceEqual(returnFile);
    }

    private static ReturnFiler Filer(CompanyProfile company)
    {
        var filer = company.Filer ?? new TaxFiler();
        return new ReturnFiler(
            company.BusinessTaxId ?? "", company.TaxRegistrationNumber ?? "", filer.County ?? "",
            filer.Name.Length > 0 ? filer.Name : company.Representative, filer.PhoneArea, filer.Phone, filer.PhoneExtension);
    }

    private static IReadOnlyList<JournalLine> SettlementLines(ReturnSources sources, VatReturn result, Func<string, Ulid> accountOf)
    {
        try
        {
            return VatSettlement.Lines(result, Documents(sources), new SettlementAccounts(
                accountOf(AccountRole.OutputVat), accountOf(AccountRole.InputVat), accountOf(AccountRole.VatCarriedForward), accountOf(AccountRole.VatPayable),
                accountOf(result[114] > 0 ? AccountRole.VatRefund : AccountRole.VatCarriedForward), accountOf(AccountRole.ServiceRevenue)));
        }
        catch (InvalidOperationException exception)
        {
            throw new UserErrorException($"{exception.Message}沒有標示為已申報，請回報這個問題。", exception);
        }
    }

    private List<string> Problems(AccountingMonth period, ReturnSources sources, decimal carriedForward)
    {
        var problems = new List<string>();
        var filer = Filer(sources.Company);
        (string Name, string Value)[] required =
        [
            ("統一編號", filer.BusinessTaxId), ("稅籍編號", filer.RegistrationNumber), ("縣市", filer.County), ("申報人姓名（或負責人）", filer.Name),
            ("電話區碼", filer.PhoneArea), ("電話", filer.Phone),
        ];
        if (required.Where(field => field.Value.Length == 0).Select(field => field.Name).ToList() is { Count: > 0 } missing)
        {
            problems.Add($"請先到「公司」頁填寫申報必要的資料：{string.Join('、', missing)}。");
        }

        if (filer.Name.Length > MaxFilerNameLength || filer.Name.Contains('|', StringComparison.Ordinal))
        {
            problems.Add($"申報人姓名最多 {MaxFilerNameLength} 個字，而且不能有「|」。請到「公司」頁填寫申報人姓名。");
        }

        if (!HasEnded(period))
        {
            problems.Add($"這一期到 {period.LastDay:yyyy-MM-dd} 才結束，現在只能看試算。");
        }

        if (sources.LastFiled is { } last && period != FilingPeriods.NextOf(last.Period))
        {
            problems.Add(period > last.Period
                ? $"請先申報 {FilingPeriods.Name(FilingPeriods.NextOf(last.Period))}，上期留抵稅額才會正確。"
                : $"已經申報過 {FilingPeriods.Name(last.Period)}，不能再申報更早的期別。");
        }

        if (sources.Documents.Where(stored => VatReturn.IsUnsupported(stored.Document)).ToList() is { Count: > 0 } unsupported)
        {
            problems.Add($"還不支援零稅率或免稅銷售，這一期請改用官方軟體申報：{NumbersOf(unsupported)}。");
        }

        if (sources.PendingIncome.Where(item => item.OccurredOn <= period.LastDay).ToList() is { Count: > 0 } pending)
        {
            problems.Add($"有 {pending.Count} 筆 PayPal 收款還沒處理，可能漏報銷售額：{string.Join('、', pending.Take(MaxListed).Select(Describe))}"
                + (pending.Count > MaxListed ? "等" : "") + "。請先到「PayPal」頁處理。");
        }

        if (carriedForward < 0 || decimal.Truncate(carriedForward) != carriedForward || carriedForward > 9_999_999_999m)
        {
            problems.Add("上期留抵稅額必須是 0 以上的整數。");
        }

        return problems;
    }

    private static string Describe(PayPalTransaction item) =>
        string.Create(CultureInfo.InvariantCulture, $"{item.OccurredOn:yyyy-MM-dd} {(item.CounterpartName.Length > 0 ? item.CounterpartName : item.TypeName)} {ExchangePosting.Text(item.Gross, item.Currency)}");

    private static List<string> Warnings(AccountingMonth period, ReturnSources sources, VatReturn result)
    {
        var warnings = new List<string>();
        if (sources.LastFiled is null && sources.EarliestPeriod is { } earliest && earliest < period)
        {
            warnings.Add($"從 {FilingPeriods.Name(earliest)}起有憑證還沒標示申報。這一期標示已申報後，就不能再申報更早的期別。");
        }

        var documents = Documents(sources);
        if (Unposted(sources) is > 0 and var count)
        {
            warnings.Add($"有 {count} 張憑證還沒過帳。可以先產生申報檔，但標示已申報之前必須全部過帳。");
        }

        if (ReturnCheck.FindGaps(documents) is { Count: > 0 } gaps)
        {
            warnings.Add($"銷項發票缺號：{string.Join('、', gaps)}。作廢或空白未使用的發票也要登錄。");
        }

        if (sources.Documents.Where(stored => HasUnusualTax(stored.Document)).ToList() is { Count: > 0 } unusual)
        {
            warnings.Add($"稅額和銷售額的 5% 不同，請核對憑證：{NumbersOf(unusual)}。");
        }

        if (sources.Documents.Where(stored => DocumentRules.IsNumberMistakenForInvoice(stored.Document)).ToList() is { Count: > 0 } mistaken)
        {
            warnings.Add($"官方軟體會把前 2 碼都是英文的憑證號碼當成發票字軌而標示錯誤，請核對憑證：{NumbersOf(mistaken)}。"
                + "號碼沒有錯時可以繼續：官方軟體註明經核對無誤仍可上傳，後面的申報書審核與勾稽審核也不受影響。實際上傳還沒有驗證過。");
        }

        if (UntestedNegativeBoxes.Any(box => result[box] < 0))
        {
            warnings.Add("固定資產的折讓大於進項，申報書有負數。這種情況還沒用官方軟體實測過，請仔細核對官方軟體顯示的金額。");
        }

        if (sources.CarriedForwardBalance != result[108])
        {
            warnings.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"帳上的留抵稅額是 {sources.CarriedForwardBalance:#,0.##} 元，和上期留抵 {result[108]:#,0} 元不同。請確認金額，或新增傳票調整。"));
        }

        return warnings;
    }

    /// <summary>其他載有稅額的憑證可以只填含稅總額，這時稅額 0 是正確的。</summary>
    private static bool HasUnusualTax(TaxDocument document) =>
        document.NeedsVoucher && !DocumentRules.IsAmountInclusive(document) && DocumentRules.ExpectedTax(document) is not 0 and var expected && expected != document.Tax;

    private static string NumbersOf(IReadOnlyList<StoredDocument> documents)
    {
        const int Shown = 5;
        var numbers = string.Join('、', documents.Take(Shown).Select(stored => stored.Document.Number));
        return documents.Count > Shown ? $"{numbers} 等 {documents.Count} 張" : numbers;
    }

    /// <summary>有退稅時才需要；欄位和官方軟體的固定資產退稅清單相同。收據在輸入時就不能是固定資產，不會列出。</summary>
    private static List<RefundItem> RefundItems(IReadOnlyList<StoredDocument> documents, VatReturn result) => result[114] <= 0 ? [] :
    [
        .. documents.Select(stored => stored.Document)
            .Where(document => document is { IsFixedAsset: true, NonDeductible: null, NeedsVoucher: true, Type.IsAllowance: false })
            .Select(document => (document, Split: DocumentPosting.Split(document)))
            .Select(item => new RefundItem(
                DateText(item.document), item.document.Number, item.document.Description.Length > 0 ? item.document.Description : "（憑證沒有填說明）",
                item.Split.Net, item.Split.Tax)),
    ];

    private static List<VatSection> Sections(VatReturn result)
    {
        return
        [
            new VatSection("銷項",
            [
                Row("三聯式發票", 1, 2), Row("電子發票、三聯式收銀機發票", 5, 6), Row("二聯式發票", 9, 10), Row("免用統一發票", 13, 14),
                Row("減：退回及折讓", 17, 18), Row("合計", 21, 22),
            ]),
            new VatSection("進項（可扣抵的進貨與費用）",
            [
                Row("三聯式發票", 28, 29), Row("電子發票、三聯式收銀機發票", 32, 33), Row("二聯式收銀機發票、其他憑證", 36, 37),
                Row("減：退出及折讓", 40, 41), Row("合計", 44, 45),
            ]),
            new VatSection("進項（可扣抵的固定資產）",
            [
                Row("三聯式發票", 30, 31), Row("電子發票、三聯式收銀機發票", 34, 35), Row("二聯式收銀機發票、其他憑證", 38, 39),
                Row("減：退出及折讓", 42, 43), Row("合計", 46, 47),
            ]),
            new VatSection("進項總金額（含不可扣抵的憑證與收據）",
                [Row("進貨及費用", 48, null), Row("固定資產", 49, null), Row("購買國外勞務", 74, null)]),
            new VatSection("稅額計算",
            [
                Tax("本期銷項稅額", 101, hasSources: true), Tax("得扣抵進項稅額", 107, hasSources: true), Tax("上期累積留抵稅額", 108),
                Tax("本期應實繳稅額", 111), Tax("本期申報留抵稅額", 112), Tax("得退稅限額", 113, hasSources: true), Tax("本期應退稅額", 114),
                Tax("本期累積留抵稅額", 115),
            ]),
        ];

        VatRow Row(string name, int amountBox, int? taxBox) => new(
            name, amountBox, result[amountBox], taxBox, taxBox is { } box ? result[box] : null, taxBox is { } second ? [amountBox, second] : [amountBox]);
        VatRow Tax(string name, int box, bool hasSources = false) => new(name, null, null, box, result[box], hasSources ? [box] : []);
    }

    private static string Output(string folder, AccountingMonth period, string businessTaxId, byte[] mediaFile, byte[] returnFile)
    {
        var target = Path.Combine(folder, RocMonth.Format(period));
        try
        {
            Directory.CreateDirectory(target);
            OutputFile.Replace(Path.Combine(target, businessTaxId + ".TXT"), mediaFile);
            OutputFile.Replace(Path.Combine(target, businessTaxId + ".TET_U"), returnFile);
            return target;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new UserErrorException("無法寫入申報檔。請確認資料夾可以寫入、磁碟空間足夠，再重新輸出。", exception);
        }
    }

    private string Status(AccountingMonth period, StoredReturn? current) => current is { Status: VatReturnStatus.Filed }
        ? $"已申報（{current.FiledOn:yyyy-MM-dd}）" + (current.Settlement is { } number ? $"，結轉傳票 {number}" : "，沒有稅額需要結轉")
        : StatusName(period, current?.Status);

    private string StatusName(AccountingMonth period, VatReturnStatus? status) => status switch
    {
        VatReturnStatus.Filed => "已申報",
        VatReturnStatus.Generated => "已產生申報檔，還沒標示申報",
        VatReturnStatus.Cancelled => "申報紀錄已取消，還沒重新申報",
        _ => HasEnded(period) ? "還沒申報" : "期別進行中",
    };

    private static string DueText(AccountingMonth period) =>
        $"申報期限 {TaxCalendar.VatDueOn(period):yyyy-MM-dd}（遇假日順延）";

    private static string DateText(TaxDocument document) =>
        document.IssuedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? document.Month.ToString();

    private static string Counterpart(TaxDocument document) =>
        document.CounterpartName.Length > 0 ? document.CounterpartName : document.CounterpartTaxId ?? "";
}
