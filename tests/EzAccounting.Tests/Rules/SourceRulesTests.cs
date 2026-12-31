namespace EzAccounting.Tests.Rules;

public class SourceRulesTests
{
    [Fact]
    public void 資料存取層以外沒有SQL與資料庫連線() => AssertClean(SourceRules.SqlOutsideDataLayer, "Core", "Tax", "Application", "Desktop");

    [Fact]
    public void 資料存取層的SQL都有參數化() => AssertClean(SourceRules.UnparameterizedSql, "Data");

    [Fact]
    public void 帳務相關各層沒有浮點數() => AssertClean(SourceRules.FloatingPoint, "Core", "Tax", "Data");

    [Fact]
    public void 沒有使用Guid() => AssertClean(SourceRules.GuidUsage, "Core", "Tax", "Data", "Application", "Desktop");

    [Fact]
    public void 介面以外沒有依賴特定平台() => AssertClean(SourceRules.PlatformSpecific, "Core", "Tax", "Data", "Application");

    private const string FixedColor = @"(?:Foreground|Background|Brush|Fill|Stroke|Color)""?(?:\s+Value)?=""(?!\{|Transparent"")|""#[0-9A-Fa-f]{3,8}""";

    /// <summary>顏色集中在 App.axaml，才能同時調整淺色與深色。</summary>
    [Fact]
    public void 畫面沒有寫死的顏色()
    {
        var views = RepositoryFiles.Sources("Desktop", "*.axaml").Where(path => !path.EndsWith("/App.axaml", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(views);
        Assert.All(views, path => Assert.DoesNotMatch(FixedColor, File.ReadAllText(path)));
    }

    [Theory]
    [InlineData("""<TextBlock Foreground="Red" />""")]
    [InlineData("""<Border BorderBrush="#D13438" />""")]
    [InlineData("""<Setter Property="Background" Value="White" />""")]
    [InlineData("""<Setter Property="Tag" Value="#FFF" />""")]
    public void 抓得到寫死的顏色(string view) => Assert.Matches(FixedColor, view);

    [Fact]
    public void 掃描範圍涵蓋所有專案()
    {
        Assert.All(["Core", "Tax", "Data", "Application", "Desktop"], project => Assert.NotEmpty(RepositoryFiles.Sources(project, "*.cs")));
        Assert.Contains(RepositoryFiles.Sources("Core", "*.cs"), path => path.EndsWith("/Ulid.cs", StringComparison.Ordinal));

        var projects = Directory.GetDirectories(Path.Combine(RepositoryFiles.Root, "src")).Select(Path.GetFileName);
        Assert.Equal(RepositoryFiles.Projects.Select(project => $"EzAccounting.{project}").Order(), projects.Order());
    }

    [Theory]
    [InlineData("""var sql = "SELECT id FROM account";""")]
    [InlineData("""var sql = "insert into account (id) values ($id)";""")]
    [InlineData("""var sql = $"UPDATE account SET name = {name}";""")]
    [InlineData("var sql = \"\"\"\n    DELETE FROM account\n    \"\"\";")]
    [InlineData("""var sql = "PRAGMA foreign_keys = OFF";""")]
    [InlineData("""var sql = "CREATE TABLE account (id BLOB)";""")]
    [InlineData("""using var connection = new SqliteConnection("");""")]
    [InlineData("""using var connection = new Microsoft.Data.Sqlite.SqliteConnection("");""")]
    [InlineData("""void Save(DbCommand command) { }""")]
    public void 抓得到資料存取層以外的SQL(string statement) => AssertViolation(SourceRules.SqlOutsideDataLayer, statement);

    [Fact]
    public void 抓得到資料存取層以外的命名空間() =>
        Assert.Equal(["sample.cs:1 直接使用資料庫套件"], SourceRules.SqlOutsideDataLayer("sample.cs", "using Microsoft.Data.Sqlite;"));

    [Theory]
    [InlineData("""command.CommandText = $"SELECT * FROM account WHERE name = '{name}'";""")]
    [InlineData("""command.CommandText = "SELECT * FROM account WHERE name = '" + name + "'";""")]
    [InlineData("""command.CommandText = string.Format("SELECT * FROM {0}", name);""")]
    [InlineData("""command.CommandText = string.Concat("DELETE FROM ", name);""")]
    [InlineData("""command.CommandText = "SELECT * FROM t".Replace("t", name);""")]
    [InlineData("""command.CommandText = Build(name);""")]
    [InlineData("""var sql = $"DROP TABLE {name}";""")]
    [InlineData("""command.CommandText += name;""")]
    [InlineData("""var sql = "SELECT * FROM account WHERE name = "; sql += name; command.CommandText = sql;""")]
    [InlineData("""var command = new SqliteCommand { CommandText = Build(name) };""")]
    [InlineData("""var command = new SqliteCommand(Build(name), connection);""")]
    public void 抓得到沒有參數化的SQL(string statement) => AssertViolation(SourceRules.UnparameterizedSql, statement);

    [Fact]
    public void 抓得到拼接方法參數的SQL() =>
        Assert.NotEmpty(SourceRules.UnparameterizedSql(
            "sample.cs", "class Sample { void Run(string sql, string name) { sql += name; command.CommandText = sql; } }"));

    [Theory]
    [InlineData("double amount = 1;")]
    [InlineData("float amount = 1;")]
    [InlineData("var amount = 0.05;")]
    [InlineData("var amount = 1f;")]
    [InlineData("System.Double amount = default;")]
    [InlineData("var amount = Double.Parse(text);")]
    [InlineData("var amounts = new List<double>();")]
    public void 抓得到浮點數(string statement) => AssertViolation(SourceRules.FloatingPoint, statement);

    [Theory]
    [InlineData("var id = Guid.NewGuid();")]
    [InlineData("var id = System.Guid.CreateVersion7();")]
    [InlineData("Guid id = default;")]
    public void 抓得到Guid(string statement) => AssertViolation(SourceRules.GuidUsage, statement);

    [Theory]
    [InlineData("""[DllImport("libobjc.dylib")] static extern void Send();""")]
    [InlineData("""[System.Runtime.InteropServices.LibraryImport("Security")] static partial void Find();""")]
    [InlineData("""[SupportedOSPlatform("macos")] void Notify() { }""")]
    [InlineData("""if (OperatingSystem.IsMacOS()) { }""")]
    [InlineData("""if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) { }""")]
    [InlineData("""Process.Start("security", "find-generic-password");""")]
    [InlineData("""var path = "/usr/bin/security";""")]
    [InlineData("""var path = home + "/Library/Keychains";""")]
    [InlineData("""var library = "/System/Library/Frameworks/Security.framework/Security";""")]
    public void 抓得到依賴特定平台(string statement) => AssertViolation(SourceRules.PlatformSpecific, statement);

    [Fact]
    public void 註解與一般文字不會被誤判()
    {
        const string source = """
            // SELECT * FROM account，double 與 Guid 只是註解
            class Sample { string text = "請選擇 Select 其中一項"; string update = "Update 完成"; decimal amount = 1.5m; }
            """;

        Assert.Empty(SourceRules.SqlOutsideDataLayer("sample.cs", source));
        Assert.Empty(SourceRules.UnparameterizedSql("sample.cs", source));
        Assert.Empty(SourceRules.FloatingPoint("sample.cs", source));
        Assert.Empty(SourceRules.GuidUsage("sample.cs", source));
        Assert.Empty(SourceRules.PlatformSpecific("sample.cs", source));
    }

    private static void AssertClean(Func<string, string, IReadOnlyList<string>> rule, params string[] projects) =>
        Assert.Empty(projects
            .SelectMany(project => RepositoryFiles.Sources(project, "*.cs"))
            .SelectMany(path => rule(Path.GetRelativePath(RepositoryFiles.Root, path), File.ReadAllText(path))));

    private static void AssertViolation(Func<string, string, IReadOnlyList<string>> rule, string statement)
    {
        var violations = rule("sample.cs", $"class Sample\n{{\n    {(statement.StartsWith('[') ? statement : $"void Run() {{ {statement} }}")}\n}}");

        Assert.NotEmpty(violations);
        Assert.All(violations, violation => Assert.StartsWith("sample.cs:3 ", violation));
    }
}
