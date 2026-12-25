using EzAccounting.Core;

namespace EzAccounting.Tax;

/// <summary>某段時間適用的營業稅規則。規則改變時新增一筆，不可修改既有的，才能重算以前的期別。</summary>
/// <param name="From">從這個月起適用。</param>
/// <param name="Rate">一般稅額計算的稅率。</param>
public sealed record VatRules(AccountingMonth From, decimal Rate)
{
    // 稅率 5%：營業稅法第 10 條，由行政院核定
    private static readonly VatRules[] Versions = [new(new AccountingMonth(1986, 4), 0.05m)];

    public static VatRules For(AccountingMonth month) => Versions.Last(rules => rules.From <= month);

    /// <summary>未含稅銷售額的稅額。</summary>
    public decimal TaxOn(decimal net) => decimal.Round(net * Rate, 0, MidpointRounding.AwayFromZero);

    /// <summary>把含稅總額拆成銷售額與稅額。</summary>
    public (decimal Net, decimal Tax) SplitInclusive(decimal gross)
    {
        var net = decimal.Round(gross / (1 + Rate), 0, MidpointRounding.AwayFromZero);
        return (net, gross - net);
    }
}
