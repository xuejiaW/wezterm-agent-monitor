using WezTermAgentMonitor;

internal static class SettingsTests
{
    public static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("wezterm-settings-");
        try
        {
            var previous = System.Globalization.CultureInfo.CurrentUICulture;
            try
            {
                foreach (var (locale, expected) in new[] { ("zh-CN", "设置"), ("en-US", "Settings"), ("fr-FR", "Settings") })
                {
                    System.Globalization.CultureInfo.CurrentUICulture = new(locale);
                    UiText.SetLanguage(AppLanguage.System);
                    Check(UiText.Settings == expected, $"system language and fallback ({locale})");
                }
                UiText.SetLanguage(AppLanguage.Chinese);
                Check(UiText.Settings == "设置", "explicit Chinese overrides system");
                UiText.SetLanguage(AppLanguage.English);
                Check(UiText.Settings == "Settings", "explicit English overrides system");
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentUICulture = previous;
                UiText.SetLanguage(AppLanguage.System);
            }
            var path = Path.Combine(directory.FullName, "settings.json");
            var service = new SettingsService(directory.FullName);
            var defaults = new AppSettings();
            Check(service.Current == defaults && File.Exists(path), "create default settings on first run");
            var clicks = defaults.Interaction;
            Check(clicks.CanActivate(ClickModifier.Primary) && !clicks.CanActivate(ClickModifier.None),
                "ordinary click cannot activate by default");
            foreach (var modifier in Enum.GetValues<ClickModifier>())
            {
                var selected = clicks with { Modifier = modifier };
                Check(Enum.GetValues<ClickModifier>().Where(key => selected.CanActivate(key)).SequenceEqual([modifier])
                    && !selected.CanActivate(null), $"only the exact modifier activates ({modifier})");
                Check(!(selected with { ClickToActivate = false }).CanActivate(modifier),
                    $"disabled blocks {modifier}");
            }

            var changed = 0;
            service.Changed += () => changed++;
            var custom = new AppSettings
            {
                Language = AppLanguage.Chinese,
                Interaction = new() { ClickToActivate = false, Modifier = ClickModifier.Alt },
                Appearance = new() { Layout = BarLayout.Expanded, Opacity = 0.68, Visibility = BarVisibility.Hidden, ShowTabsWithoutAgents = false }
            };
            service.Save(custom);
            service.Refresh();
            Check(changed == 1 && new SettingsService(directory.FullName).Current == custom,
                "UI save survives restart and does not echo");
            var display = custom.Appearance;
            Check(!display.Includes(new TabSnapshot { Panes = [new()] })
                && display.Includes(new TabSnapshot { Panes = [new() { PaneId = 0 }] })
                && display.Includes(new TabSnapshot { Panes = [new() { Status = "waiting" }] }),
                "filter excludes placeholders and keeps agent tabs including legacy snapshots");

            void Edit(string json)
            {
                File.WriteAllText(path, json);
                service.Refresh();
            }
            foreach (var json in new[] { "{", "null", """{"appearance":null}""",
                         """{"interaction":{"modifier":"Unknown"}}""", """{"appearance":{"opacity":0}}""", """{"appearance":{"layout":"Bad"}}""",
                         """{"language":42}""", """{"version":2}""" })
            {
                Edit(json);
                Check(service.Error == SettingsError.Invalid && service.Current == custom && File.ReadAllText(path) == json,
                    $"invalid edit preserves file and active values ({json})");
            }

            Edit("""{"language":"English","appearance":{"visibility":"Always"},"interaction":{"modifier":"None"}}""");
            Check(service.Error == SettingsError.None && service.Current.Language == AppLanguage.English &&
                service.Current.Appearance.Visibility == BarVisibility.Always &&
                service.Current.Appearance.Opacity == defaults.Appearance.Opacity &&
                service.Current.Interaction.CanActivate(ClickModifier.None),
                "external edit recovers immediately with defaults for missing properties");
            service.Save(defaults);
            Check(new SettingsService(directory.FullName).Current == defaults, "restore defaults on disk");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception($"Failed: {name}");
        Console.WriteLine($"PASS {name}");
    }
}
