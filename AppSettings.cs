namespace WezTermAgentMonitor;

internal enum AppLanguage { System, Chinese, English }
internal enum AppTheme { System, Light, Dark }
internal enum ClickModifier { None, Primary, Alt, Shift }
internal enum BarLayout { Standard, Compact, Expanded }
internal enum BarVisibility { Auto, Always, Hidden }

internal sealed record InteractionSettings
{
    public bool ClickToActivate { get; init; } = true;
    public ClickModifier Modifier { get; init; } = ClickModifier.Primary;
    public bool CanActivate(ClickModifier? pressed) => ClickToActivate && Modifier == pressed;
}

internal sealed record AppearanceSettings
{
    public AppTheme Theme { get; init; } = AppTheme.System;
    public BarLayout Layout { get; init; } = BarLayout.Standard;
    public BarVisibility Visibility { get; init; } = BarVisibility.Auto;
    public double Scale { get; init; } = 1;
    public bool ClickThrough { get; init; }
    public bool Animate { get; init; } = true;
    public double Opacity { get; init; } = 0.9;
    public bool ShowTabsWithoutAgents { get; init; } = true;

    public bool Includes(TabSnapshot tab) => ShowTabsWithoutAgents ||
        tab.Panes.Any(pane => pane.PaneId.HasValue || pane.Status is "working" or "idle" or "waiting");
}

internal sealed record AppSettings
{
    public int Version { get; init; } = 1;
    public bool RefineStatus { get; init; } = true;
    public AppLanguage Language { get; init; } = AppLanguage.System;
    public InteractionSettings Interaction { get; init; } = new();
    public AppearanceSettings Appearance { get; init; } = new();

    public bool IsValid() => Version == 1 && Enum.IsDefined(Language) &&
        Interaction != null && Enum.IsDefined(Interaction.Modifier) &&
        Appearance is { Scale: >= 0.8 and <= 1.5, Opacity: >= 0.2 and <= 1 } && Enum.IsDefined(Appearance.Theme) &&
        Enum.IsDefined(Appearance.Visibility) && Enum.IsDefined(Appearance.Layout);
}
