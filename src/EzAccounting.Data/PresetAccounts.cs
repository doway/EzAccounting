using EzAccounting.Core;

namespace EzAccounting.Data;

/// <summary>
/// 預設科目。編號與名稱依經濟部「商業會計項目表（112 年度及以後適用版本）」，
/// 例外見 specs/002-accounting-core/research.md R1。
/// </summary>
internal static class PresetAccounts
{
    public static readonly IReadOnlyList<(string Code, string Name, AccountType Type, string? Role)> All =
    [
        ("1111", "庫存現金", AccountType.Asset, AccountRole.Cash),
        ("1113", "銀行存款", AccountType.Asset, AccountRole.Bank),
        ("1191", "應收帳款", AccountType.Asset, AccountRole.AccountsReceivable),
        ("1213", "其他應收款", AccountType.Asset, null),
        ("1222", "預付所得稅", AccountType.Asset, null),
        ("1262", "預付租金", AccountType.Asset, null),
        ("1265", "其他預付費用", AccountType.Asset, null),
        ("1266", "預付貨款", AccountType.Asset, null),
        ("1268", "進項稅額", AccountType.Asset, AccountRole.InputVat),
        ("1269", "留抵稅額", AccountType.Asset, AccountRole.VatCarriedForward),
        ("1284", "存出保證金", AccountType.Asset, null),
        ("1431", "辦公設備—成本", AccountType.Asset, null),
        ("1432", "累計折舊—辦公設備", AccountType.Asset, null),
        ("1531", "電腦軟體—成本", AccountType.Asset, null),
        ("1533", "累計攤銷—電腦軟體", AccountType.Asset, null),

        ("2112", "銀行借款", AccountType.Liability, null),
        ("2171", "應付帳款", AccountType.Liability, AccountRole.AccountsPayable),
        ("2191", "應付薪資", AccountType.Liability, null),
        ("2192", "應付租金", AccountType.Liability, null),
        ("2194", "應付營業稅", AccountType.Liability, AccountRole.VatPayable),
        ("2195", "應付稅捐—其他", AccountType.Liability, null),
        ("2197", "其他應付費用", AccountType.Liability, null),
        ("2201", "應付股利", AccountType.Liability, null),
        ("2204", "銷項稅額", AccountType.Liability, AccountRole.OutputVat),
        ("2211", "本期所得稅負債", AccountType.Liability, null),
        ("2221", "預收貨款", AccountType.Liability, null),
        ("2222", "預收收入", AccountType.Liability, null),
        ("2252", "代收款", AccountType.Liability, null),
        ("2393", "業主（股東）往來", AccountType.Liability, AccountRole.OwnerAccount),

        ("311", "資本（或股本）", AccountType.Equity, AccountRole.Capital),
        ("3311", "法定盈餘公積", AccountType.Equity, null),
        ("3351", "累積盈虧", AccountType.Equity, AccountRole.RetainedEarnings),

        ("4114", "銷貨折讓", AccountType.Revenue, AccountRole.SalesAllowance),
        ("4121", "勞務收入", AccountType.Revenue, AccountRole.ServiceRevenue),
        ("4141", "其他營業收入", AccountType.Revenue, null),

        ("5611", "勞務成本", AccountType.Cost, null),

        ("6111", "薪資支出", AccountType.Expense, null),
        ("6112", "租金支出", AccountType.Expense, null),
        ("6113", "文具用品", AccountType.Expense, null),
        ("6114", "旅費", AccountType.Expense, null),
        ("6115", "運費", AccountType.Expense, null),
        ("6116", "郵電費", AccountType.Expense, null),
        ("6117", "修繕費", AccountType.Expense, null),
        ("6118", "廣告費", AccountType.Expense, null),
        ("6119", "水電瓦斯費", AccountType.Expense, null),
        ("6120", "保險費", AccountType.Expense, null),
        ("6121", "交際費", AccountType.Expense, null),
        ("6122", "捐贈", AccountType.Expense, null),
        ("6123", "稅捐", AccountType.Expense, null),
        ("6125", "折舊", AccountType.Expense, null),
        ("6126", "各項耗竭及攤提", AccountType.Expense, null),
        ("6128", "伙食費", AccountType.Expense, null),
        ("6129", "職工福利", AccountType.Expense, null),
        ("6130", "研究發展費用", AccountType.Expense, null),
        ("6131", "佣金支出", AccountType.Expense, null),
        ("6132", "訓練費", AccountType.Expense, null),
        ("6133", "勞務費", AccountType.Expense, null),
        ("6134", "其他營業費用", AccountType.Expense, null),
        ("6135", "軟體及雲端服務費", AccountType.Expense, AccountRole.SoftwareExpense),

        ("7111", "利息收入", AccountType.NonOperatingIncome, null),
        ("7181", "兌換利益", AccountType.NonOperatingIncome, AccountRole.ExchangeGain),
        ("7236", "手續費收入", AccountType.NonOperatingIncome, null),
        ("7151", "利息費用", AccountType.NonOperatingExpense, null),
        ("7182", "兌換損失", AccountType.NonOperatingExpense, AccountRole.ExchangeLoss),
        ("7243", "手續費支出", AccountType.NonOperatingExpense, AccountRole.FeeExpense),

        ("8211", "所得稅費用（或利益）", AccountType.IncomeTax, null),
    ];
}
