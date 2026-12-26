using System.Resources;
using System.Runtime.CompilerServices;

namespace WezTermAgentMonitor;

internal static class UiText
{
    private static readonly ResourceManager Text = new("WezTermAgentMonitor.Resources.UiText", typeof(UiText).Assembly);

    public static string AppTitle => Get();
    public static string AuthorizeAccessibility => Get();
    public static string AccessibilityRequired => Get();
    public static string ResetPosition => Get();
    public static string Exit => Get();
    public static string AwaitingStatus => Get();
    public static string StatusOutdated => Get();
    public static string AgentNotDetected => Get();
    public static string Terminal => Get();
    public static string Working => Get();
    public static string Idle => Get();
    public static string Waiting => Get();

    private static string Get([CallerMemberName] string key = "") =>
        Text.GetString(key) ?? throw new MissingManifestResourceException(key);
}
