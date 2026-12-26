using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Styling;

namespace WezTermAgentMonitor;

public partial class App : Application
{
    private readonly IDesktopPlatform _platform;

    internal SettingsService Settings { get; }

    public App() : this(Program.Platform) { }

    internal App(IDesktopPlatform platform)
    {
        _platform = platform;
        Settings = new SettingsService(platform.DataDirectory);
        UiText.SetLanguage(Settings.Current.Language);
        Settings.Changed += () =>
        {
            UiText.SetLanguage(Settings.Current.Language);
            ApplyTheme();
        };
    }

    private void ApplyTheme() => RequestedThemeVariant = Settings.Current.Appearance.Theme switch
    {
        AppTheme.Light => ThemeVariant.Light,
        AppTheme.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default
    };

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ApplyTheme();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(_platform, Settings);
            var menu = new NativeMenu();
            var details = new NativeMenuItem(window.Expanded ? UiText.Collapse : UiText.Expand);
            details.Click += (_, _) => window.ToggleDetails();
            menu.Add(details);
            var preferences = new NativeMenuItem(UiText.Settings);
            preferences.Click += (_, _) => window.ShowSettings();
            menu.Add(preferences);
            NativeMenuItem? accessibility = null;
            if (_platform.Accessibility is { } settings)
            {
                accessibility = new NativeMenuItem(UiText.AuthorizeAccessibility)
                {
                    IsVisible = !settings.HasAccess()
                };
                if (accessibility.IsVisible)
                    Console.Error.WriteLine(UiText.AccessibilityRequired);
                accessibility.Click += (_, _) => settings.Open();
                menu.Add(accessibility);
                menu.NeedsUpdate += (_, _) => accessibility.IsVisible = !settings.HasAccess();
            }

            var reset = new NativeMenuItem(UiText.ResetPosition);
            reset.Click += (_, _) => window.ResetPosition();
            menu.Add(reset);
            var quit = new NativeMenuItem(UiText.Exit);
            quit.Click += (_, _) => desktop.Shutdown();
            menu.Add(quit);
            // macOS tints template artwork for the current menu bar background.
            var image = OperatingSystem.IsMacOS() ? "RadarTemplate.png" : "RadarSmall.png";
            using var icon = AssetLoader.Open(new Uri($"avares://WezTermAgentMonitor/Assets/{image}"));
            var tray = new TrayIcon
            {
                Icon = new WindowIcon(icon),
                ToolTipText = window.Title,
                Menu = menu,
                IsVisible = false
            };
            if (OperatingSystem.IsMacOS()) MacOSProperties.SetIsTemplateIcon(tray, true);
            tray.IsVisible = true;
            Settings.Changed += () =>
            {
                details.Header = window.Expanded ? UiText.Collapse : UiText.Expand;
                preferences.Header = UiText.Settings;
                if (accessibility != null) accessibility.Header = UiText.AuthorizeAccessibility;
                reset.Header = UiText.ResetPosition;
                quit.Header = UiText.Exit;
                tray.ToolTipText = UiText.AppTitle;
            };
            if (desktop.Args?.Contains("--settings") == true)
                Avalonia.Threading.Dispatcher.UIThread.Post(window.ShowSettings);
            desktop.Exit += (_, _) =>
            {
                window.Dispose();
                tray.Dispose();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
