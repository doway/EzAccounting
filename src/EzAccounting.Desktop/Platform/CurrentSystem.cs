using EzAccounting.Application;

namespace EzAccounting.Desktop;

internal static class CurrentSystem
{
    public static HostSystem Host { get; } = OperatingSystem.IsWindows() ? HostSystem.Windows : HostSystem.Mac;

    /// <summary>打包時放授權檔的位置，見 scripts/build-app.sh 與 scripts/build-windows.sh。</summary>
    public static string NoticeDirectory { get; } = Host == HostSystem.Windows
        ? AppContext.BaseDirectory
        : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources"));
}
