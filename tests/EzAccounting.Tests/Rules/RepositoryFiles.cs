using System.Reflection;

namespace EzAccounting.Tests.Rules;

/// <summary>規則檢查要讀取的專案檔案。</summary>
internal static class RepositoryFiles
{
    public static string Root { get; } = Path.GetFullPath(
        typeof(RepositoryFiles).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RepositoryRoot").Value!);

    /// <summary>產品專案名稱（不含 EzAccounting. 前綴）。</summary>
    public static readonly IReadOnlyList<string> Projects = ["Core", "Tax", "Data", "Application", "Desktop"];

    public static string ProjectDirectory(string project) => Path.Combine(Root, "src", $"EzAccounting.{project}");

    public static string ProjectFile(string project) => Path.Combine(ProjectDirectory(project), $"EzAccounting.{project}.csproj");

    /// <summary>專案內自己撰寫的檔案，不含建置產物。</summary>
    public static IReadOnlyList<string> Sources(string project, string pattern) =>
        [.. Directory.EnumerateFiles(ProjectDirectory(project), pattern, SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(ProjectDirectory(project), path)
                .Split(Path.DirectorySeparatorChar)
                .Any(part => part is "bin" or "obj"))
            .Order(StringComparer.Ordinal)];
}
