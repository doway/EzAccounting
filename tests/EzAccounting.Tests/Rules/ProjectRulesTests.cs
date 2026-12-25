using System.Xml.Linq;

namespace EzAccounting.Tests.Rules;

public class ProjectRulesTests
{
    private static readonly ProjectInfo Valid = new(
        new Dictionary<string, string>
        {
            ["TargetFramework"] = "net10.0",
            ["TreatWarningsAsErrors"] = "true",
            ["Nullable"] = "enable",
            ["DisableTransitiveProjectReferences"] = "true",
            ["NoWarn"] = "1701;1702",
        },
        Projects: ["Core"],
        Packages: ["Microsoft.Data.Sqlite"]);

    [Fact]
    public async Task 專案參考套件與建置設定符合規定()
    {
        var projects = await Task.WhenAll(RepositoryFiles.Projects.Select(async project =>
            (Name: project, Info: await ProjectRules.EvaluateAsync(project, TestContext.Current.CancellationToken))));

        Assert.Empty(projects.SelectMany(project => ProjectRules.Violations(project.Name, project.Info)));

        // 確認真的有讀到內容，而不是因為空清單才通過
        Assert.Equal(["Application"], projects.Single(project => project.Name == "Desktop").Info.Projects);
        Assert.Equal(["Microsoft.Data.Sqlite"], projects.Single(project => project.Name == "Data").Info.Packages);
    }

    [Fact]
    public void 其他層在編譯時看不到資料庫套件()
    {
        var reference = XDocument.Load(RepositoryFiles.ProjectFile("Data")).Descendants("PackageReference")
            .Single(element => (string?)element.Attribute("Include") == "Microsoft.Data.Sqlite");

        Assert.Contains("compile", ((string?)reference.Attribute("PrivateAssets"))?.Split(';') ?? []);

        // 執行檔必須留給程式使用，因此不能設成 all 或 runtime
        Assert.DoesNotContain("runtime", ((string?)reference.Attribute("PrivateAssets"))!.Split(';'));
        Assert.DoesNotContain("all", ((string?)reference.Attribute("PrivateAssets"))!.Split(';'));
    }

    [Fact]
    public void Avalonia建置遙測維持關閉()
    {
        var version = XDocument.Load(Path.Combine(RepositoryFiles.Root, "Directory.Packages.props")).Descendants("PackageVersion")
            .Single(element => (string?)element.Attribute("Include") == "Avalonia").Attribute("Version")!.Value;
        var assets = File.ReadAllText(Path.Combine(RepositoryFiles.ProjectDirectory("Desktop"), "obj", "project.assets.json"));
        Assert.Contains($"\"Avalonia/{version}\"", assets);

        // 套件內送出統計的目標名稱，必須和 Directory.Build.targets 覆寫的相同
        var packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        var senders = Directory.GetDirectories(Path.Combine(packages, "avalonia.buildservices"))
            .Where(directory => assets.Contains($"\"Avalonia.BuildServices/{Path.GetFileName(directory)}\""))
            .SelectMany(directory => Directory.GetFiles(directory, "*.targets", SearchOption.AllDirectories))
            .SelectMany(path => XDocument.Load(path).Descendants().Where(element => element.Name.LocalName == "Target"))
            .Select(target => (string?)target.Attribute("Name"))
            .Distinct();
        var overridden = XDocument.Load(Path.Combine(RepositoryFiles.Root, "Directory.Build.targets")).Descendants("Target")
            .Where(target => !target.HasElements)
            .Select(target => (string?)target.Attribute("Name"));

        Assert.NotEmpty(senders);
        Assert.Empty(senders.Except(overridden));
    }

    [Fact]
    public void 符合規定的樣本沒有違規() => Assert.Empty(ProjectRules.Violations("Data", Valid));

    [Fact]
    public void 抓得到不允許的專案參考() =>
        Assert.Equal(["Data 不可參考專案 Application"], ProjectRules.Violations("Data", Valid with { Projects = ["Core", "Application"] }));

    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore.Sqlite")]
    [InlineData("Xamarin.Mac")]
    public void 抓得到不允許的套件(string package) =>
        Assert.Equal([$"Data 不可使用套件 {package}"], ProjectRules.Violations("Data", Valid with { Packages = [package] }));

    [Theory]
    [InlineData("TargetFramework", "net10.0-macos")]
    [InlineData("TreatWarningsAsErrors", "")]
    [InlineData("Nullable", "disable")]
    [InlineData("DisableTransitiveProjectReferences", "false")]
    [InlineData("NoWarn", "1701;1702;CS0618")]
    public void 抓得到不正確的建置設定(string property, string value) =>
        Assert.Single(ProjectRules.Violations("Data", Valid with { Properties = new Dictionary<string, string>(Valid.Properties) { [property] = value } }));
}
