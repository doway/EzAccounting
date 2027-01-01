using EzAccounting.Application;
using EzAccounting.Data;

namespace EzAccounting.Tests.Application;

public sealed class StartupServiceTests : IDisposable
{
    private readonly TestDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void 預設放在應用程式支援資料夾()
    {
        var location = DataLocation.Resolve(null);

        Assert.False(location.IsCustom);
        Assert.True(Path.IsPathFullyQualified(location.Directory));
        Assert.Equal("EzAccounting", Path.GetFileName(location.Directory));
        if (OperatingSystem.IsMacOS())
        {
            Assert.EndsWith("/Library/Application Support/EzAccounting", location.Directory);
        }
    }

    [Fact]
    public void 環境變數可改變資料位置() =>
        Assert.Equal(new DataLocation(_directory.Path, IsCustom: true), DataLocation.Resolve(_directory.Path));

    [Fact]
    public void 相對路徑會被拒絕且不建立任何檔案()
    {
        var service = new StartupService(DataLocation.Resolve("相對/路徑"), _ => throw new InvalidOperationException("不應該執行到這裡"));

        var failed = Assert.IsType<StartupResult.Failed>(service.Start());

        Assert.Contains(DataLocation.EnvironmentVariable, failed.Description);
    }

    [Fact]
    public void 成功時回報資料庫版本()
    {
        var ready = Assert.IsType<StartupResult.Ready>(Service().Start());

        Assert.Equal(MigrationScript.LoadEmbedded().Count, ready.DatabaseVersion);
    }

    [Fact]
    public void 失敗時保留原檔並可在修正後重試()
    {
        var path = _directory.File(DatabaseInitializer.FileName);
        var service = Service();
        service.Start();
        var valid = File.ReadAllBytes(path);
        var broken = "不是資料庫，而且長度超過檔頭的一百個位元組。"u8.ToArray().Concat(new byte[200]).ToArray();
        File.WriteAllBytes(path, broken);

        Assert.IsType<StartupResult.Failed>(service.Start());
        Assert.Equal(broken, File.ReadAllBytes(path));

        File.WriteAllBytes(path, valid);
        Assert.IsType<StartupResult.Ready>(service.Start());
    }

    [Fact]
    public void 每一種錯誤都有不同的中文標題與說明()
    {
        var texts = Enum.GetValues<DatabaseStartupError>().Select(StartupService.Describe).ToList();

        Assert.All(texts, text => Assert.Matches(@"\p{IsCJKUnifiedIdeographs}{2}", text.Title));
        Assert.All(texts, text => Assert.Matches(@"\p{IsCJKUnifiedIdeographs}{2}", text.Description));
        Assert.Equal(texts.Count, texts.Select(text => text.Title).Distinct().Count());
    }

    [Fact]
    public void 未預期的錯誤也會回報而不是當掉()
    {
        var service = new StartupService(DataLocation.Resolve(_directory.Path), _ => throw new InvalidOperationException("測試用"));

        var failed = Assert.IsType<StartupResult.Failed>(service.Start());

        Assert.Contains("測試用", failed.Detail);
    }

    private StartupService Service() => new(DataLocation.Resolve(_directory.Path), HostSystem.Mac);
}
