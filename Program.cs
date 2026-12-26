using Avalonia;
using Avalonia.Controls;

namespace WezTermAgentMonitor;

internal static class Program
{
    internal static IDesktopPlatform Platform { get; } = SelectPlatform();

    [STAThread]
    public static void Main(string[] args)
    {
        using var instance = Platform.TryAcquireInstance();
        if (instance is not null)
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    private static IDesktopPlatform SelectPlatform()
    {
        if (OperatingSystem.IsMacOS()) return new MacDesktopPlatform();
        if (OperatingSystem.IsWindows()) return new WindowsDesktopPlatform();
        throw new PlatformNotSupportedException("WezTerm Agent Monitor supports Windows and macOS.");
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure(() => new App(Platform))
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = false, DisableSetProcessName = true })
            .LogToTrace();
}
