using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WezTermAgentMonitor;

public partial class MainWindow : Window, IDisposable
{
    private const string InactiveColor = "#5c6370";
    private readonly IDesktopPlatform _platform;
    private readonly SnapshotStore _store;
    private readonly PaneTracker _tracker = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly string _positionPath;
    private readonly ActivationService _activation;
    private readonly CancellationTokenSource _shutdown = new();
    private SettingsService Settings { get; }
    private SettingsWindow? _preferences;
    private readonly MenuItem _open = new();
    private readonly MenuItem _exit = new();
    private (Point Start, ActivationTarget? Target)? _press;
    private bool _dragging;
    private bool _activating;
    private DateTime _messageUntil;
    private string _lastDisplay = "";
    private (PixelPoint Position, DateTime Due)? _pendingPosition;
    private PixelPoint? _lastSavedPosition;

    public MainWindow() : this(Program.Platform, ((App)Application.Current!).Settings) { }

    internal MainWindow(IDesktopPlatform platform, SettingsService settings)
    {
        _platform = platform;
        _store = new SnapshotStore(platform.DataDirectory);
        _activation = new ActivationService(platform.DataDirectory, _store,
            platform.VerifyFocusAsync, platform.ActivateApplication);
        _positionPath = Path.Combine(platform.DataDirectory, "position.json");
        Settings = settings;
        InitializeComponent();
        _open.Click += (_, _) => ShowSettings();
        _exit.Click += OnExitClicked;
        ContextMenu = new ContextMenu { Items = { _open, _exit } };
        Settings.Changed += ApplySettings;
        ApplySettings();
        platform.ConfigurePanel(this);
        SetInitialPosition();
        PositionChanged += (_, _) =>
        {
            _pendingPosition = (Position, DateTime.UtcNow + _timer.Interval);
            UpdateWidthLimit();
        };
        _timer.Tick += (_, _) =>
        {
            Settings.Refresh();
            Refresh();
        };
        _timer.Start();
    }

    internal void ShowSettings()
    {
        if (_preferences == null)
        {
            _preferences = new SettingsWindow();
            _preferences.Closed += (_, _) => _preferences = null;
            _preferences.Show();
        }
        if (_preferences.WindowState == WindowState.Minimized) _preferences.WindowState = WindowState.Normal;
        _preferences.Activate();
    }

    private void ApplySettings()
    {
        Title = UiText.AppTitle;
        _open.Header = UiText.Settings;
        _exit.Header = UiText.Exit;
        Opacity = Settings.Current.Appearance.Opacity;
        _messageUntil = DateTime.MinValue;
        if (_timer.IsEnabled) Refresh();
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
            _tracker.Observe(snapshots, new DateTimeOffset(now).ToUnixTimeSeconds());
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        var hasFreshTabs = snapshots?.Any(item => !item.Stale && item.Snapshot.Tabs.Count > 0) == true;
        var visibility = Settings.Current.Appearance.Visibility;
        if (visibility == BarVisibility.Hidden ||
            (visibility == BarVisibility.Auto && !_dragging && now >= _messageUntil && !_platform.ShouldShow(hasFreshTabs)))
        {
            if (IsVisible) Hide();
            return;
        }

        // The bar may not have keyboard focus when the modifier changes under a stationary pointer.
        if (IsPointerOver && _press == null)
            TabsControl.Classes.Set("ready", CanActivate(_platform.HoverModifiers()));
        if (snapshots is not null) UpdateTabs(snapshots);
        if (!IsVisible) Show();
    }

    private void UpdateTabs(IReadOnlyList<(StatusSnapshot Snapshot, bool Stale)> snapshots)
    {
        var tabs = snapshots.SelectMany(item => item.Snapshot.Tabs
            .Where(Settings.Current.Appearance.Includes)
            .Select(tab => ToDisplay(item.Snapshot, tab, item.Stale))).ToArray();
        var stale = tabs.Any(tab => tab.Stale);
        var display = JsonSerializer.Serialize(tabs);
        if (display != _lastDisplay)
        {
            _lastDisplay = display;
            TabsControl.ItemsSource = tabs;
        }
        if (DateTime.UtcNow < _messageUntil) return;
        MessageText.IsVisible = tabs.Length == 0 || stale;
        MessageText.Text = stale ? UiText.StatusOutdated :
            snapshots.Any(item => item.Snapshot.Tabs.Count > 0) ? UiText.NoAgents : UiText.AwaitingStatus;
    }

    private DisplayTab ToDisplay(StatusSnapshot snapshot, TabSnapshot tab, bool stale)
    {
        var interaction = Settings.Current.Interaction;
        string Hint(string text, bool pane = false)
        {
            if (stale) return UiText.StatusOutdated;
            if (!interaction.ClickToActivate) return text;
            if (tab.TabId == null || string.IsNullOrEmpty(snapshot.SessionId)) return UiText.UpdateBridge;
            return text + "\n" + UiText.Gesture(pane ? UiText.PaneHint : UiText.TabHint, interaction.Modifier);
        }
        var dots = tab.Panes.Select(pane => new DisplayDot(
            stale ? InactiveColor : SafeColor(pane.Color), Hint(Label(pane.Status), pane.PaneId.HasValue), pane.PaneId)).ToArray();
        if (dots.Length == 0) dots = [new DisplayDot(InactiveColor, Hint(UiText.AgentNotDetected), null)];
        var title = string.IsNullOrWhiteSpace(tab.Title) ? UiText.Terminal : tab.Title;
        return new DisplayTab($"{tab.Index}:", title, dots,
            new ActivationTarget(snapshot.PublisherId, snapshot.SessionId, snapshot.WindowId, tab.TabId), stale, Hint(title));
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
            if (File.Exists(_positionPath))
            {
                var position = JsonSerializer.Deserialize<SavedPosition>(File.ReadAllText(_positionPath));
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

    private bool CanActivate(KeyModifiers keys) => Settings.Current.Interaction.CanActivate(keys switch
    {
        KeyModifiers.None => ClickModifier.None,
        KeyModifiers.Control when !OperatingSystem.IsMacOS() => ClickModifier.Primary,
        KeyModifiers.Meta when OperatingSystem.IsMacOS() => ClickModifier.Primary,
        KeyModifiers.Alt => ClickModifier.Alt,
        KeyModifiers.Shift => ClickModifier.Shift,
        _ => null
    });

    private ActivationTarget? HitTarget(Point point)
    {
        if (this.InputHitTest(point) is not Control hit) return null;
        var tab = hit.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("tab"));
        if (tab?.DataContext is not DisplayTab display) return null;
        return display.Target with { PaneId = (hit.DataContext as DisplayDot)?.PaneId };
    }

    private void OnBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
        var point = e.GetPosition(this);
        _press = (point, CanActivate(e.KeyModifiers) ? HitTarget(point) : null);
        _dragging = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private static bool Moved(Point delta) => delta.X * delta.X + delta.Y * delta.Y > 16;

    private void OnBarMoved(object? sender, PointerEventArgs e)
    {
        TabsControl.Classes.Set("ready", CanActivate(e.KeyModifiers) && _press == null);
        if (_press is not { } press) return;
        var point = e.GetPosition(this);
        if (!_dragging && !Moved(point - press.Start)) return;
        _dragging = true;
        var offset = new PixelVector((int)Math.Round(press.Start.X * RenderScaling),
            (int)Math.Round(press.Start.Y * RenderScaling));
        Position = this.PointToScreen(point) - offset;
    }

    private void OnBarCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _press = null;
        _dragging = false;
    }

    private async void OnBarReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left || _press is not { } press) return;
        var dragged = _dragging;
        _press = null;
        _dragging = false;
        e.Pointer.Capture(null);
        var point = e.GetPosition(this);
        if (dragged || Moved(point - press.Start) || _activating || press.Target == null ||
            !CanActivate(e.KeyModifiers) || HitTarget(point) != press.Target) return;

        _activating = true;
        try
        {
            var result = await _activation.ActivateAsync(press.Target, _shutdown.Token);
            _messageUntil = DateTime.MinValue;
            if (result == ActivationResult.Success) return;
            MessageText.Text = result switch
            {
                ActivationResult.UpdateBridge => UiText.UpdateBridge,
                ActivationResult.Stale => UiText.StatusOutdated,
                ActivationResult.Unavailable => UiText.InstanceUnavailable,
                ActivationResult.WindowClosed => UiText.WindowClosed,
                ActivationResult.TabClosed => UiText.TabClosed,
                ActivationResult.PaneClosed => UiText.PaneClosed,
                ActivationResult.FocusFailed => UiText.FocusFailed,
                _ => UiText.RequestFailed
            };
            MessageText.IsVisible = true;
            _messageUntil = DateTime.UtcNow.AddSeconds(3);
        }
        catch (OperationCanceledException) { }
        finally { _activating = false; }
    }

    private void SavePosition(PixelPoint point)
    {
        _pendingPosition = null;
        if (_lastSavedPosition == point) return;
        try
        {
            Directory.CreateDirectory(_platform.DataDirectory);
            var position = new SavedPosition(point.X, point.Y, PhysicalPixels: true);
            File.WriteAllText(_positionPath, JsonSerializer.Serialize(position));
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
        _shutdown.Cancel();
        _shutdown.Dispose();
        if (_pendingPosition is { } pending) SavePosition(pending.Position);
        _store.Stop();
    }

    private sealed record SavedPosition(double Left, double Top, bool PhysicalPixels = false);
}
