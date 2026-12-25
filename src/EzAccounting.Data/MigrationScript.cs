using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace EzAccounting.Data;

/// <summary>一支升級腳本。已合併到 main 的腳本不可修改，否則既有資料庫的指紋會不符。</summary>
internal sealed partial record MigrationScript(int Version, string Name, string Sql)
{
    /// <summary>內容指紋。換行先統一成 LF，避免不同電腦簽出的換行不同而誤判。</summary>
    public string Checksum => Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes(Sql.ReplaceLineEndings("\n"))));

    /// <summary>讀取內嵌於程式的 <c>Migrations/NNNN_名稱.sql</c>，依編號排序。</summary>
    public static IReadOnlyList<MigrationScript> LoadEmbedded()
    {
        var assembly = typeof(MigrationScript).Assembly;
        return InOrder(assembly.GetManifestResourceNames().Select(resource =>
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            return Parse(resource, reader.ReadToEnd());
        }));
    }

    internal static MigrationScript Parse(string path, string sql)
    {
        var match = FileNamePattern().Match(path);
        return match.Success
            ? new MigrationScript(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), match.Groups[2].Value, sql)
            : throw new InvalidOperationException($"升級腳本的檔名不符合 NNNN_小寫英文名稱.sql：{path}");
    }

    internal static IReadOnlyList<MigrationScript> InOrder(IEnumerable<MigrationScript> scripts)
    {
        var ordered = scripts.OrderBy(script => script.Version).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].Version != i + 1)
            {
                throw new InvalidOperationException($"升級腳本的編號必須從 0001 連續遞增，缺少或重複：{i + 1:0000}");
            }
        }

        return ordered;
    }

    [GeneratedRegex(@"^Migrations/(\d{4})_([a-z][a-z0-9_]*)\.sql$")]
    private static partial Regex FileNamePattern();
}
