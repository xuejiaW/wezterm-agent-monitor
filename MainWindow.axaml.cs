using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace WezTermAgentMonitor;

public partial class MainWindow : Window, IDisposable
{
    private const string InactiveColor = "#5c6370";
    private readonly IDesktopPlatform _platform;
    private readonly SnapshotStore _store;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly string _settingsPath;
    private string _lastDisplay = "";
    private (PixelPoint Position, DateTime Due)? _pendingPosition;
    private PixelPoint? _lastSavedPosition;

    public MainWindow() : this(Program.Platform) { }

    internal MainWindow(IDesktopPlatform platform)
    {
        _platform = platform;
        _store = new SnapshotStore(platform.DataDirectory);
        _settingsPath = Path.Combine(platform.DataDirectory, "position.json");
        InitializeComponent();
        platform.ConfigurePanel(this);
        SetInitialPosition();
        PositionChanged += (_, _) =>
        {
            _pendingPosition = (Position, DateTime.UtcNow + _timer.Interval);
            UpdateWidthLimit();
        };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
    }

    private void Refresh()
    {
        var now = DateTime.UtcNow;
        if (_pendingPosition is { } pending && now >= pending.Due) SavePosition(pending.Position);

        IReadOnlyList<(StatusSnapshot Snapshot, bool Stale)>? snapshots = null;
        try
        {
            _store.Heartbeat(now);
            snapshots = _store.Read(now);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        var hasFreshTabs = snapshots?.Any(item => !item.Stale && item.Snapshot.Tabs.Count > 0) == true;
        if (!_platform.ShouldShow(hasFreshTabs))
        {
            if (IsVisible) Hide();
            return;
        }

        if (snapshots is not null) UpdateTabs(snapshots);
        if (!IsVisible) Show();
    }

    private void UpdateTabs(IReadOnlyList<(StatusSnapshot Snapshot, bool Stale)> snapshots)
    {
        var tabs = snapshots.SelectMany(item => item.Snapshot.Tabs.Select(tab => ToDisplay(tab, item.Stale))).ToArray();
        var stale = snapshots.Any(item => item.Stale);
        var display = JsonSerializer.Serialize(tabs) + stale;
        if (display == _lastDisplay) return;

        _lastDisplay = display;
        TabsControl.ItemsSource = tabs;
        MessageText.IsVisible = tabs.Length == 0 || stale;
        MessageText.Text = tabs.Length == 0 ? UiText.AwaitingStatus : UiText.StatusOutdated;
    }

    private static DisplayTab ToDisplay(TabSnapshot tab, bool stale)
    {
        var dots = tab.Panes.Select(pane => new DisplayDot(
            stale ? InactiveColor : SafeColor(pane.Color), stale ? UiText.StatusOutdated : Label(pane.Status))).ToArray();
        if (dots.Length == 0) dots = [new DisplayDot(InactiveColor, UiText.AgentNotDetected)];
        return new DisplayTab($"{tab.Index}:", string.IsNullOrWhiteSpace(tab.Title) ? UiText.Terminal : tab.Title, dots);
    }

    private static string SafeColor(string color) =>
        color.Length == 7 && color[0] == '#' && color.AsSpan(1).ToString().All(Uri.IsHexDigit)
            ? color : InactiveColor;

    private static string Label(string status) => status switch
    {
        "working" => UiText.Working, "idle" => UiText.Idle, "waiting" => UiText.Waiting, _ => UiText.AgentNotDetected
    };

    private void SetInitialPosition()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var position = JsonSerializer.Deserialize<SavedPosition>(File.ReadAllText(_settingsPath));
                var scale = position?.PhysicalPixels == false ? Screens.Primary?.Scaling ?? 1 : 1;
                if (position is not null && double.IsFinite(position.Left) && double.IsFinite(position.Top))
                {
                    var point = new PixelPoint((int)Math.Round(position.Left * scale), (int)Math.Round(position.Top * scale));
                    if (Screens.All.Any(screen => screen.WorkingArea.Contains(point)))
                    {
                        Position = point;
                        _lastSavedPosition = point;
                        UpdateWidthLimit();
                        return;
                    }
                }
            }
        }
        catch (IOException) { }
        catch (JsonException) { }
        catch (UnauthorizedAccessException) { }
        ResetPosition();
    }

    internal void ResetPosition()
    {
        if (Screens.Primary is { } screen)
        {
            var offset = (int)Math.Round(12 * screen.Scaling);
            Position = new PixelPoint(screen.WorkingArea.X + offset, screen.WorkingArea.Y + offset);
        }
        UpdateWidthLimit();
        SavePosition(Position);
    }

    private void UpdateWidthLimit()
    {
        if ((Screens.ScreenFromPoint(Position) ?? Screens.Primary) is { } screen)
            TabsControl.MaxWidth = Math.Max(200, screen.WorkingArea.Width / screen.Scaling - 155);
    }

    private void OnDragStart(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void SavePosition(PixelPoint point)
    {
        _pendingPosition = null;
        if (_lastSavedPosition == point) return;
        try
        {
            Directory.CreateDirectory(_platform.DataDirectory);
            var position = new SavedPosition(point.X, point.Y, PhysicalPixels: true);
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(position));
            _lastSavedPosition = point;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void OnExitClicked(object? sender, RoutedEventArgs e) =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();

    public void Dispose()
    {
        _timer.Stop();
        if (_pendingPosition is { } pending) SavePosition(pending.Position);
        _store.Stop();
    }

    private sealed record SavedPosition(double Left, double Top, bool PhysicalPixels = false);
}
