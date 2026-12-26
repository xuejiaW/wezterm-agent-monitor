using Avalonia;
using Avalonia.Controls;

namespace WezTermAgentMonitor;

internal static class Program
{
    internal static IDesktopPlatform Platform { get; } = SelectPlatform();

    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--agent-event", var agent])
        {
            AgentInbox.Forward(Platform.DataDirectory, agent);
            return;
        }
        if (args is ["--install-hooks" or "--remove-hooks", "codex" or "claude"])
        {
            try { HookConfig.User(args[1]).SetRegistered(args[0] == "--install-hooks"); }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                Environment.ExitCode = 1;
            }
            return;
        }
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
