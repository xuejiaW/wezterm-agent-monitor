using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;

namespace WezTermAgentMonitor;

public partial class App : Application
{
    private readonly IDesktopPlatform _platform;

    public App() : this(Program.Platform) { }

    internal App(IDesktopPlatform platform) => _platform = platform;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(_platform);
            var menu = new NativeMenu();
            if (_platform.Accessibility is { } settings)
            {
                var accessibility = new NativeMenuItem(UiText.AuthorizeAccessibility)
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
            using var icon = AssetLoader.Open(new Uri("avares://WezTermAgentMonitor/Assets/terminal.png"));
            var tray = new TrayIcon
            {
                Icon = new WindowIcon(icon),
                ToolTipText = window.Title,
                Menu = menu,
                IsVisible = true
            };
            desktop.Exit += (_, _) =>
            {
                window.Dispose();
                tray.Dispose();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
