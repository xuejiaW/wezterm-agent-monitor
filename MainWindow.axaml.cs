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
    private sealed record Counter(string Color, int Count, string Label, bool IsWorking = false);
    private BarLayout _collapsed = BarLayout.Standard;
    private readonly MenuItem _details = new();
    private string _lastDetails = "";
    private DetailRow[] _visibleRows = [];
    private Counts? _lastCounts;
    internal bool Expanded => Settings.Current.Appearance.Layout == BarLayout.Expanded;
    private readonly IDesktopPlatform _platform;
    private readonly SnapshotStore _store;
    private readonly AgentInbox _inbox = new();
    private readonly StatusResolver _resolver = new();
    private readonly PaneTracker _tracker = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly string _positionPath;
    private readonly ActivationService _activation;
    private readonly CancellationTokenSource _shutdown = new();
    private SettingsService Settings { get; }
    private SettingsWindow? _preferences;
    private readonly MenuItem _open = new();
    private readonly MenuItem _exit = new();
    private (Point Start, ActivationTarget? Target, bool Summary)? _press;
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
        _details.Click += OnToggleDetails;
        _open.Click += (_, _) => ShowSettings();
        _exit.Click += OnExitClicked;
        ContextMenu = new ContextMenu { Items = { _details, _open, _exit } };
        Settings.Changed += ApplySettings;
        ActualThemeVariantChanged += (_, _) => _lastCounts = null;
        ApplySettings();
        platform.ConfigurePanel(this);
        SetInitialPosition();
        SizeChanged += (_, _) => KeepOnScreen();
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
        _ = _inbox.ListenAsync(_store.ListenerId, _shutdown.Token);
        _timer.Start();
    }

    internal void ShowSettings()
    {
        if (_preferences == null)
        {
            _preferences = new SettingsWindow();
            _preferences.HooksRemoved += _resolver.ForgetAgent;
            _preferences.UpdateHookActivity(_resolver);
            _preferences.Closed += (_, _) => _preferences = null;
            _preferences.Show();
        }
        if (_preferences.WindowState == WindowState.Minimized) _preferences.WindowState = WindowState.Normal;
        _preferences.Activate();
    }

    internal void ToggleDetails()
    {
        var current = Settings.Current;
        if (Settings.Error == SettingsError.Invalid) { ShowSettings(); return; }
        Settings.Save(current with
        {
            Appearance = current.Appearance with { Layout = Expanded ? _collapsed : BarLayout.Expanded }
        });
    }

    private void OnToggleDetails(object? sender, RoutedEventArgs e) => ToggleDetails();

    private void OnFilterChanged(object? sender, RoutedEventArgs e)
    {
        if (_timer.IsEnabled) Refresh();
    }

    private void ApplySettings()
    {
        Title = UiText.AppTitle;
        _open.Header = UiText.Settings;
        _exit.Header = UiText.Exit;
        var appearance = Settings.Current.Appearance;
        if (!Expanded) _collapsed = appearance.Layout;
        TabScroll.IsVisible = appearance.Layout == BarLayout.Standard;
        Summary.IsVisible = !TabScroll.IsVisible;
        ExpandedPanel.IsVisible = Expanded;
        ReleaseHiddenIndicators();
        PendingOnly.Content = UiText.PendingOnly;
        _details.Header = Expanded ? UiText.Collapse : UiText.Expand;
        ToolTip.SetTip(DetailsButton, _details.Header);
        Avalonia.Automation.AutomationProperties.SetName(DetailsButton, (string)_details.Header!);
        Chevron.RenderTransform = new Avalonia.Media.RotateTransform(Expanded ? 180 : 0);
        _lastCounts = null;
        _lastDetails = "";
        ToolTip.SetTip(Grip, UiText.DragHint);
        Zoom.LayoutTransform = new Avalonia.Media.ScaleTransform(appearance.Scale, appearance.Scale);
        Surface.Classes.Set("animate", appearance.Animate && _platform.MotionAllowed);
        _platform.SetClickThrough(this, appearance.ClickThrough);
        UpdateWidthLimit();
        Opacity = appearance.Opacity;
        _messageUntil = DateTime.MinValue;
        if (_timer.IsEnabled) Refresh();
    }

    // Detach animated templates when switching layouts or hiding the bar.
    private void ReleaseHiddenIndicators()
    {
        if (!IsVisible || !TabScroll.IsVisible)
        {
            TabsControl.ItemsSource = null;
            _lastDisplay = "";
        }
        if (!IsVisible || !Summary.IsVisible)
        {
            Counters.ItemsSource = null;
            _lastCounts = null;
        }
        if (!IsVisible || !Expanded)
        {
            Rows.ItemsSource = null;
            _visibleRows = [];
            _lastDetails = "";
        }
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
            var time = new DateTimeOffset(now);
            _resolver.Apply(snapshots, _inbox.Drain(), time.ToUnixTimeMilliseconds(), Settings.Current.RefineStatus);
            _preferences?.UpdateHookActivity(_resolver);
            _tracker.Observe(snapshots, time.ToUnixTimeSeconds());
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        var hasFreshTabs = snapshots?.Any(item => !item.Stale && item.Snapshot.Tabs.Count > 0) == true;
        var visibility = Settings.Current.Appearance.Visibility;
        if (visibility == BarVisibility.Hidden ||
            (visibility == BarVisibility.Auto && !_dragging && now >= _messageUntil && !_platform.ShouldShow(hasFreshTabs)))
        {
            if (IsVisible)
            {
                Hide();
                ReleaseHiddenIndicators();
            }
            return;
        }

        // The bar may not have keyboard focus when the modifier changes under a stationary pointer.
        if (IsPointerOver && _press == null)
            Surface.Classes.Set("ready", CanActivate(_platform.HoverModifiers()));
        if (snapshots is not null) UpdateTabs(snapshots);
        if (!IsVisible) Show();
    }

    private void UpdateTabs(IReadOnlyList<(StatusSnapshot Snapshot, bool Stale)> snapshots)
    {
        var light = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light;
        var model = BarPresentation.Build(snapshots, _tracker, Settings.Current,
            PendingOnly.IsChecked == true, light);
        if (TabScroll.IsVisible)
        {
            var display = JsonSerializer.Serialize(model.Tabs);
            if (display != _lastDisplay)
            {
                _lastDisplay = display;
                TabsControl.ItemsSource = model.Tabs;
            }
        }
        else if (_lastCounts != model.Counts)
        {
            var c = model.Counts;
            var counters = new List<Counter>
            {
                new("#E5C07B", c.Waiting, UiText.Waiting),
                new("#98C379", c.Working, UiText.Working, c.Working > 0),
                new("#61AFEF", c.Idle, UiText.Idle)
            };
            if (c.Approval > 0) counters.Insert(0, new("#FF994C", c.Approval, UiText.Approval));
            if (c.Errors > 0) counters.Insert(0, new("#FF697A", c.Errors, UiText.Failed));
            if (c.Unread > 0) counters.Add(new("#D997EB", c.Unread, UiText.Unread));
            if (c.Terminals > 0) counters.Add(new("#9099A8", c.Terminals, UiText.Terminal));
            if (c.Stale > 0) counters.Add(new("#E58C83", c.Stale, UiText.Outdated));
            Counters.ItemsSource = counters.Select(c => c with { Color = BarPresentation.IndicatorColor(c.Color, light) }).ToArray();
            _lastCounts = c;
        }
        if (Expanded)
        {
            EmptyDetails.IsVisible = snapshots.Count > 0 && model.Details.Length == 0;
            EmptyDetails.Text = PendingOnly.IsChecked == true ? UiText.NothingPending : UiText.NoAgents;
            var content = JsonSerializer.Serialize(model.Details);
            if (_lastDetails != content)
            {
                _lastDetails = content;
                _visibleRows = model.Details;
                Rows.ItemsSource = _visibleRows;
            }
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var row in _visibleRows) row.Tick(now);
        }
        if (DateTime.UtcNow < _messageUntil) return;
        var stale = TabScroll.IsVisible && model.Counts.Stale > 0;
        MessageText.IsVisible = stale || snapshots.Count == 0 || (TabScroll.IsVisible && model.Tabs.Length == 0);
        MessageText.Text = stale ? UiText.StatusOutdated : snapshots.Count > 0 ? UiText.NoAgents : UiText.AwaitingStatus;
    }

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
        {
            var scale = screen.Scaling * Settings.Current.Appearance.Scale;
            var width = screen.WorkingArea.Width / scale;
            var height = screen.WorkingArea.Height / scale;
            TabScroll.MaxWidth = Math.Clamp(width - 168, 120, 1050);
            Counters.MaxWidth = Math.Max(100, width - 168);
            MessageText.MaxWidth = Math.Min(420, width - 32);
            ExpandedPanel.Width = Math.Min(352, width - 32);
            DetailsScroll.MaxHeight = Math.Clamp(height - 170, 70, 358);
        }
    }

    private void KeepOnScreen()
    {
        if (_dragging || Screens.ScreenFromPoint(Position) is not { } screen) return;
        var bounds = screen.WorkingArea;
        var x = bounds.Right - (int)Math.Ceiling(ClientSize.Width * screen.Scaling);
        var y = bounds.Bottom - (int)Math.Ceiling(ClientSize.Height * screen.Scaling);
        var point = new PixelPoint(Math.Clamp(Position.X, bounds.X, Math.Max(bounds.X, x)),
            Math.Clamp(Position.Y, bounds.Y, Math.Max(bounds.Y, y)));
        if (Position != point) Position = point;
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
        var ancestors = hit.GetSelfAndVisualAncestors().OfType<Border>();
        if (ancestors.FirstOrDefault(b => b.Classes.Contains("detail"))?.DataContext is DetailRow row)
            return row.Target;
        var tab = ancestors.FirstOrDefault(b => b.Classes.Contains("tab"));
        if (tab?.DataContext is not DisplayTab display) return null;
        return display.Target with { PaneId = (hit.DataContext as DisplayDot)?.PaneId };
    }

    private bool HitSummary(PointerEventArgs e) =>
        Summary.IsVisible && new Rect(Summary.Bounds.Size).Contains(e.GetPosition(Summary));

    private void OnBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
        var point = e.GetPosition(this);
        var summary = HitSummary(e);
        var target = CanActivate(e.KeyModifiers) ? HitTarget(point) : null;
        if (!Grip.IsPointerOver && !summary && target == null) return;
        _press = (point, target, summary);
        _dragging = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private static bool Moved(Point delta) => delta.X * delta.X + delta.Y * delta.Y > 16;

    private void OnBarMoved(object? sender, PointerEventArgs e)
    {
        Surface.Classes.Set("ready", CanActivate(e.KeyModifiers) && _press == null);
        if (_press is not { Summary: false, Target: null } press) return;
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
        if (dragged || Moved(point - press.Start)) return;
        if (press.Summary && HitSummary(e)) { ToggleDetails(); return; }
        if (_activating || press.Target == null ||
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
