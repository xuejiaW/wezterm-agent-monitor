using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace WezTermAgentMonitor;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settings;
    private bool _loading = true;
    private bool _updatingLogin;
    private AppLanguage? _language;
    internal event Action<string>? HooksRemoved;

    internal void UpdateHookActivity(StatusResolver resolver)
    {
        string Activity(string agent) => resolver.LastMatched(agent) is { } at
            ? string.Format(UiText.HookLastMatched, at.ToLocalTime())
            : UiText.HookNoEvents;
        CodexActivity.Text = Activity("codex");
        ClaudeActivity.Text = Activity("claude");
    }

    public SettingsWindow()
    {
        _settings = ((App)Avalonia.Application.Current!).Settings;
        InitializeComponent();
        Navigation.SelectionChanged += (_, _) =>
        {
            GeneralPage.IsVisible = Navigation.SelectedIndex == 0;
            BarPage.IsVisible = Navigation.SelectedIndex == 1;
            DetectionPage.IsVisible = Navigation.SelectedIndex == 2;
            PageScroll.ScrollToHome();
        };
        _settings.Changed += Render;
        Activated += (_, _) => RefreshLogin();
        Closed += (_, _) => _settings.Changed -= Render;
        Render();
    }

    private void Localize()
    {
        Title = UiText.SettingsTitle;
        BrandName.Text = UiText.AppTitle;
        GeneralHeader.Text = GeneralNav.Text = UiText.General;
        ThemeLabel.Text = UiText.Theme;
        SystemTheme.Text = UiText.FollowSystem;
        LightTheme.Text = UiText.Light;
        DarkTheme.Text = UiText.Dark;
        SaveHint.Text = UiText.AutoSave;
        LanguageLabel.Text = UiText.Language;
        LoginLabel.Text = UiText.StartAtLogin;
        RefreshLogin();
        Languages.ItemsSource = new[] { UiText.FollowSystem, "中文", "English" };
        InteractionHeader.Text = UiText.Interaction;
        ClickLabel.Text = UiText.EnableClick;
        ModifierLabel.Text = UiText.Modifier;
        Modifiers.ItemsSource = Enum.GetValues<ClickModifier>().Select(UiText.ModifierName).ToArray();
        DisplayHeader.Text = BarNav.Text = UiText.FloatingBar;
        LayoutLabel.Text = UiText.Layout;
        Layouts.ItemsSource = new[] { UiText.Standard, UiText.Compact, UiText.Expanded };
        VisibilityLabel.Text = UiText.Visibility;
        VisibilityModes.ItemsSource = new[] { UiText.Automatic, UiText.Always, UiText.Hidden };
        ScaleLabel.Text = UiText.Scale;
        AnimateLabel.Text = UiText.Animate;
        ClickThroughLabel.Text = UiText.ClickThrough;
        OpacityLabel.Text = UiText.Opacity;
        ShowEmptyLabel.Text = UiText.ShowEmpty;
        DefaultsButton.Content = UiText.Defaults;
        DoneButton.Content = UiText.Done;
        DetectionHeader.Text = DetectionNav.Text = UiText.Detection;
        RefineLabel.Text = UiText.Refine;
        RefineHint.Text = UiText.RefineHint;
        HookHeader.Text = UiText.HookHeader;
        HookInfo.Text = UiText.HookInfo;
        UpdateHooks();
    }

    private void LoginChanged(object? sender, RoutedEventArgs e)
    {
        if (!_loading && !_updatingLogin) RefreshLogin(StartAtLogin.IsChecked == true);
    }

    private void RefreshLogin(bool? requested = null)
    {
        var state = requested is bool enable ? LoginStartup.Set(enable) : LoginStartup.Read();
        if (requested != null && state == LoginState.Unavailable) state = LoginStartup.Read();
        _updatingLogin = true;
        StartAtLogin.IsChecked = state is LoginState.On or LoginState.NeedsApproval;
        StartAtLogin.IsEnabled = state is not (LoginState.Conflict or LoginState.Unavailable);
        _updatingLogin = false;
        LoginHint.Text = state switch
        {
            LoginState.Conflict => UiText.LoginConflict,
            LoginState.Unavailable => UiText.LoginProblem,
            _ when requested != null && requested != StartAtLogin.IsChecked => UiText.LoginProblem,
            LoginState.NeedsApproval => UiText.LoginApproval,
            _ => UiText.LoginHint
        };
    }

    private void ToggleHooks(object? sender, RoutedEventArgs e) => UpdateHooks(sender as Button);

    private void UpdateHooks(Button? toggle = null)
    {
        var failed = false;
        var any = false;
        foreach (var (button, label, name, agent) in new[] {
            (CodexHooks, CodexRegistration, "Codex", "codex"),
            (ClaudeHooks, ClaudeRegistration, "Claude Code", "claude") })
        {
            label.Text = name;
            try
            {
                var config = HookConfig.User(agent);
                var registration = config.Registration();
                if (button == toggle)
                {
                    config.SetRegistered(registration.Registered == 0);
                    registration = config.Registration();
                    if (registration.Registered == 0) HooksRemoved?.Invoke(agent);
                }
                label.Text = name + " · " + string.Format(UiText.HookRegistration,
                    registration.Registered, registration.Total);
                var registered = registration.Registered > 0;
                any |= registered;
                button.Content = registered ? UiText.RemoveHooks : UiText.AddHooks;
                button.IsEnabled = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                System.Text.Json.JsonException or InvalidOperationException or InvalidDataException or ArgumentException)
            {
                button.IsEnabled = false;
                button.Content = UiText.AddHooks;
                failed = true;
            }
        }
        HookNotice.IsVisible = any || failed;
        HookMessage.Text = failed ? UiText.HookProblem : UiText.HookReview;
    }

    private void Render()
    {
        _loading = true;
        var settings = _settings.Current;
        if (_language != settings.Language)
        {
            _language = settings.Language;
            Localize();
        }

        Languages.SelectedIndex = (int)settings.Language;
        var interaction = settings.Interaction;
        EnableClick.IsChecked = interaction.ClickToActivate;
        RefineStatus.IsChecked = settings.RefineStatus;
        ModifierRow.IsEnabled = interaction.ClickToActivate;
        ModifierRow.Opacity = interaction.ClickToActivate ? 1 : 0.5;
        Modifiers.SelectedIndex = (int)interaction.Modifier;
        InteractionHint.Text = interaction.ClickToActivate
            ? UiText.Gesture(UiText.ClickHint, interaction.Modifier) + " " + UiText.DragHint
            : UiText.DragHint;

        var appearance = settings.Appearance;
        Themes.SelectedIndex = (int)appearance.Theme;
        Layouts.SelectedIndex = (int)appearance.Layout;
        VisibilityModes.SelectedIndex = (int)appearance.Visibility;
        VisibilityHint.IsVisible = appearance.Visibility != BarVisibility.Always;
        VisibilityHint.Text = appearance.Visibility == BarVisibility.Hidden ? UiText.HiddenHint : UiText.AutoHint;
        ScaleSlider.Value = appearance.Scale * 100;
        ScaleValue.Text = $"{ScaleSlider.Value:0}%";
        Animate.IsChecked = appearance.Animate;
        ClickThrough.IsChecked = appearance.ClickThrough;
        OpacitySlider.Value = Math.Round(appearance.Opacity * 100);
        OpacityValue.Text = $"{OpacitySlider.Value:0}%";
        ShowEmpty.IsChecked = appearance.ShowTabsWithoutAgents;
        ErrorText.IsVisible = _settings.Error != SettingsError.None;
        ErrorText.Text = _settings.Error == SettingsError.Invalid ? UiText.InvalidSettings : UiText.AccessError;
        Fields.IsEnabled = _settings.Error != SettingsError.Invalid;
        _loading = false;
    }

    private void ChoiceChanged(object? sender, SelectionChangedEventArgs e) => Save();
    private void ToggleChanged(object? sender, RoutedEventArgs e) => Save();
    private void SliderChanged(object? sender, RangeBaseValueChangedEventArgs e) => Save();

    private void Save()
    {
        if (_loading || Themes.SelectedIndex < 0 || Languages.SelectedIndex < 0 || Modifiers.SelectedIndex < 0 ||
            Layouts.SelectedIndex < 0 || VisibilityModes.SelectedIndex < 0) return;
        _settings.Save(new AppSettings
        {
            RefineStatus = RefineStatus.IsChecked == true,
            Language = (AppLanguage)Languages.SelectedIndex,
            Interaction = new InteractionSettings
            {
                ClickToActivate = EnableClick.IsChecked == true,
                Modifier = (ClickModifier)Modifiers.SelectedIndex
            },
            Appearance = new AppearanceSettings
            {
                Theme = (AppTheme)Themes.SelectedIndex,
                Layout = (BarLayout)Layouts.SelectedIndex,
                Visibility = (BarVisibility)VisibilityModes.SelectedIndex,
                Scale = ScaleSlider.Value / 100,
                Animate = Animate.IsChecked == true,
                ClickThrough = ClickThrough.IsChecked == true,
                Opacity = Math.Round(OpacitySlider.Value) / 100,
                ShowTabsWithoutAgents = ShowEmpty.IsChecked == true
            }
        });
        if (_settings.Error != SettingsError.None) Render();
    }

    private void RestoreDefaults(object? sender, RoutedEventArgs e) => _settings.Save(new AppSettings());
    private void Done(object? sender, RoutedEventArgs e) => Close();
}
