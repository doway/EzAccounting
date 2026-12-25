namespace EzAccounting.Core;

/// <summary>
/// 統一編號的檢查碼。規則來自財政部財政資訊中心「營利事業統一編號檢查碼邏輯修正說明」：
/// https://www.fia.gov.tw/singlehtml/3?cntId=c4d9cff38c8642ef8872774ee9987283
/// </summary>
public static class BusinessTaxId
{
    private static readonly int[] Weights = [1, 2, 1, 2, 1, 2, 4, 1];

    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length != Weights.Length || !text.All(char.IsAsciiDigit))
        {
            return false;
        }

        var sum = text.Select((c, i) => (c - '0') * Weights[i]).Sum(product => (product / 10) + (product % 10));

        // 第七碼為 7 時乘積是 28，2+8=10 可以取 1 或 0
        return sum % 5 == 0 || (text[6] == '7' && (sum - 9) % 5 == 0);
    }
}
