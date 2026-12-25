using System.Diagnostics;
using System.Text.Json;

namespace EzAccounting.Tests.Rules;

/// <param name="Properties">MSBuild 實際計算後的屬性，不是檔案上的文字。</param>
internal sealed record ProjectInfo(
    IReadOnlyDictionary<string, string> Properties, IReadOnlyList<string> Projects, IReadOnlyList<string> Packages);

internal static class ProjectRules
{
    /// <summary>規格 FR-016：每一層可以直接參考的專案。</summary>
    public static readonly IReadOnlyDictionary<string, string[]> AllowedProjects = new Dictionary<string, string[]>
    {
        ["Core"] = [],
        ["Tax"] = ["Core"],
        ["Data"] = ["Core"],
        ["Application"] = ["Core", "Tax", "Data"],
        ["Desktop"] = ["Application"],
    };

    /// <summary>
    /// 每一層可以使用的套件。新增套件時要同時修改這裡，並先確認授權與 GPL-3.0 相容；
    /// 憲章禁止的套件（例如 EF Core）不可加入。
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> AllowedPackages = new Dictionary<string, string[]>
    {
        ["Core"] = [],
        ["Tax"] = [],
        ["Data"] = ["Microsoft.Data.Sqlite"],
        ["Application"] = [],
        ["Desktop"] = ["Avalonia", "Avalonia.Desktop", "Avalonia.Themes.Fluent", "CommunityToolkit.Mvvm", "SkiaSharp"],
    };

    private static readonly IReadOnlyDictionary<string, string> RequiredProperties = new Dictionary<string, string>
    {
        // 目標框架不含平台（例如 net10.0-macos），才能同時建置 Windows 版
        ["TargetFramework"] = "net10.0",
        ["TreatWarningsAsErrors"] = "true",
        ["Nullable"] = "enable",
        ["DisableTransitiveProjectReferences"] = "true",
    };

    public static IReadOnlyList<string> Violations(string project, ProjectInfo info) =>
    [
        .. info.Projects.Except(AllowedProjects[project]).Select(name => $"{project} 不可參考專案 {name}"),
        .. info.Packages.Except(AllowedPackages[project]).Select(name => $"{project} 不可使用套件 {name}"),
        .. RequiredProperties
            .Where(required => info.Properties.GetValueOrDefault(required.Key) != required.Value)
            .Select(required => $"{project} 的 {required.Key} 應為 {required.Value}，實際為「{info.Properties.GetValueOrDefault(required.Key)}」"),
        .. info.Properties.GetValueOrDefault("NoWarn", "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Except(["1701", "1702"])
            .Select(code => $"{project} 壓抑了警告 {code}"),
    ];

    /// <summary>由 MSBuild 計算專案的實際設定，才能發現設定檔沒有被匯入之類的問題。</summary>
    public static async Task<ProjectInfo> EvaluateAsync(string project, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            ArgumentList =
            {
                "msbuild", RepositoryFiles.ProjectFile(project), "-nologo",
                $"-getProperty:{string.Join(',', RequiredProperties.Keys.Append("NoWarn"))}",
                "-getItem:ProjectReference,PackageReference",
            },
        };
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        Assert.True(process.ExitCode == 0, output);

        using var json = JsonDocument.Parse(output);
        var items = json.RootElement.GetProperty("Items");
        return new ProjectInfo(
            json.RootElement.GetProperty("Properties").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!),
            [.. Identities(items, "ProjectReference").Select(path => path.Split('\\', '/')[^1].Replace("EzAccounting.", "").Replace(".csproj", ""))],
            [.. Identities(items, "PackageReference")]);
    }

    private static IEnumerable<string> Identities(JsonElement items, string type) =>
        items.GetProperty(type).EnumerateArray().Select(item => item.GetProperty("Identity").GetString()!);
}
