using System.Globalization;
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

    public static string UpdateBridge => Get();
    public static string InstanceUnavailable => Get();
    public static string WindowClosed => Get();
    public static string TabClosed => Get();
    public static string PaneClosed => Get();
    public static string FocusFailed => Get();
    public static string RequestFailed => Get();

    public static string Settings => Get();
    public static string SettingsTitle => Get();
    public static string Language => Get();
    public static string FollowSystem => Get();
    public static string Interaction => Get();
    public static string EnableClick => Get();
    public static string Modifier => Get();
    public static string NoModifier => Get();
    public static string DragHint => Get();
    public static string ClickHint => Get();
    public static string TabHint => Get();
    public static string PaneHint => Get();
    public static string Display => Get();
    public static string Visibility => Get();
    public static string Automatic => Get();
    public static string Always => Get();
    public static string Hidden => Get();
    public static string AutoHint => Get();
    public static string HiddenHint => Get();
    public static string Opacity => Get();
    public static string ShowEmpty => Get();
    public static string Defaults => Get();
    public static string Done => Get();
    public static string InvalidSettings => Get();
    public static string AccessError => Get();
    public static string NoAgents => Get();

    private static CultureInfo _culture = CultureInfo.CurrentUICulture;

    public static void SetLanguage(AppLanguage language) => _culture = language switch
    {
        AppLanguage.Chinese => CultureInfo.GetCultureInfo("zh"),
        AppLanguage.English => CultureInfo.GetCultureInfo("en"),
        _ => CultureInfo.CurrentUICulture
    };

    public static string ModifierName(ClickModifier modifier) => modifier switch
    {
        ClickModifier.Primary => OperatingSystem.IsMacOS() ? "Command" : "Ctrl",
        ClickModifier.Alt => OperatingSystem.IsMacOS() ? "Option" : "Alt",
        ClickModifier.Shift => "Shift",
        _ => NoModifier
    };

    public static string Gesture(string template, ClickModifier modifier)
    {
        var prefix = modifier == ClickModifier.None ? "" : ModifierName(modifier) + " + ";
        var text = string.Format(template, prefix);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string Get([CallerMemberName] string key = "") =>
        Text.GetString(key, _culture) ?? throw new MissingManifestResourceException(key);
}
