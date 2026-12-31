using EzAccounting.Application;

namespace EzAccounting.Tests.Application;

public sealed class AppearanceSettingsTests : IDisposable
{
    private readonly TestDirectory _directory = new();

    private string FilePath => Path.Combine(_directory.Path, "appearance.json");

    private AppearanceSettings Settings => new(DataLocation.Resolve(_directory.Path));

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void 還沒選過時跟隨系統而且不會建立檔案()
    {
        Assert.Equal(Appearance.System, Settings.Load());
        Assert.False(File.Exists(FilePath));
    }

    [Theory]
    [InlineData(Appearance.Light)]
    [InlineData(Appearance.Dark)]
    [InlineData(Appearance.System)]
    public void 記得上次的選擇(Appearance appearance)
    {
        Settings.Save(appearance == Appearance.Dark ? Appearance.Light : Appearance.Dark);
        Settings.Save(appearance);

        Assert.Equal(appearance, Settings.Load());
        Assert.Equal([FilePath], Directory.GetFiles(_directory.Path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"Appearance":null}""")]
    [InlineData("""{"Appearance":"Purple"}""")]
    [InlineData("""{"Appearance":2}""")]
    public void 檔案壞掉或不認得時跟隨系統而且可以重新選擇(string content)
    {
        File.WriteAllText(FilePath, content);

        Assert.Equal(Appearance.System, Settings.Load());

        Settings.Save(Appearance.Dark);
        Assert.Equal(Appearance.Dark, Settings.Load());
    }

    [Fact]
    public void 無法寫入時說明沒有記住()
    {
        var settings = new AppearanceSettings(DataLocation.Resolve(_directory.File("不存在")));

        Assert.Contains("沒有記住", Assert.Throws<UserErrorException>(() => settings.Save(Appearance.Dark)).Message);
        Assert.Equal(Appearance.System, settings.Load());
    }
}
