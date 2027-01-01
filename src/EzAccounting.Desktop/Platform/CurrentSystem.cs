using EzAccounting.Application;

namespace EzAccounting.Desktop;

internal static class CurrentSystem
{
    public static HostSystem Host { get; } = OperatingSystem.IsWindows() ? HostSystem.Windows : HostSystem.Mac;
}
