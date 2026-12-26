using WezTermAgentMonitor;

internal static class SettingsTests
{
    public static void Run()
    {
        if (OperatingSystem.IsWindows()) CheckLoginStartup();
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
                var labels = typeof(UiText).GetProperties().Where(p => p.PropertyType == typeof(string)).ToArray();
                foreach (var language in new[] { AppLanguage.English, AppLanguage.Chinese })
                {
                    UiText.SetLanguage(language);
                    Check(labels.Length > 0 && labels.All(p => !string.IsNullOrWhiteSpace((string?)p.GetValue(null))),
                        $"all {labels.Length} interface labels resolve ({language})");
                }
                UiText.SetLanguage(AppLanguage.Chinese);
                Check(UiText.Settings == "设置", "explicit Chinese overrides system");
                Check(UiText.AppTitle == "Agent Radar" && UiText.SettingsTitle == "Agent Radar 设置" &&
                    UiText.FloatingBar == "悬浮栏", "Chinese product name and bar settings are distinct");
                Check(UiText.StartAtLogin == "开机自启动" && UiText.LoginApproval.Contains("系统设置"),
                    "Chinese login controls");
                UiText.SetLanguage(AppLanguage.English);
                Check(UiText.Settings == "Settings", "explicit English overrides system");
                Check(UiText.AppTitle == "Agent Radar" && UiText.SettingsTitle == "Agent Radar settings" &&
                    UiText.FloatingBar == "Floating bar", "English product name and bar settings are distinct");
                Check(UiText.StartAtLogin == "Start at login" && UiText.LoginApproval.Contains("System Settings"),
                    "English login controls");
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
                Appearance = new() { Theme = AppTheme.Dark, Layout = BarLayout.Expanded, Opacity = 0.68, Scale = 1.5, Animate = false, ClickThrough = true, Visibility = BarVisibility.Hidden, ShowTabsWithoutAgents = false }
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
                         """{"interaction":{"modifier":"Unknown"}}""", """{"appearance":{"scale":0}}""", """{"appearance":{"opacity":0}}""", """{"appearance":{"layout":"Bad"}}""",
                         """{"appearance":{"theme":"invalid"}}""", """{"language":42}""", """{"version":2}""" })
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
            Check(service.Current.Appearance.Theme == AppTheme.System, "old settings inherit the system theme");
            Edit("""{"appearance":{"theme":"Light"}}""");
            Check(service.Current.Appearance.Theme == AppTheme.Light, "apply external light theme");
            Check(BarPresentation.IndicatorColor("#98c379", true) == "#178456" &&
                BarPresentation.IndicatorColor("#98c379", false) == "#98c379" &&
                BarPresentation.IndicatorColor("#ABCDEF", true) == "#ABCDEF", "light status contrast and custom colors");
            service.Save(defaults);
            Check(new SettingsService(directory.FullName).Current == defaults, "restore defaults on disk");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void CheckLoginStartup()
    {
        // Exercise the registry adapter without touching the user's actual Run key.
        var path = @"Software\WezTermAgentMonitor.Test." + Guid.NewGuid().ToString("N");
        const string exe = @"C:\用户\Test Folder\WezTermAgentMonitor.exe";
        const string name = "WezTermAgentMonitor";
        var user = Microsoft.Win32.Registry.CurrentUser;
        try
        {
            Check(WindowsLogin.Access(exe, null, path) == LoginState.Off && user.OpenSubKey(path) == null,
                "reading startup status creates no registration");
            Check(WindowsLogin.Access(exe, true, path) == LoginState.On &&
                WindowsLogin.Access(exe, true, path) == LoginState.On, "startup registration is idempotent");
            using var key = user.OpenSubKey(path, true)!;
            Check(key.ValueCount == 1 && key.GetValue(name) as string == "\"" + exe + "\"",
                "quote the exact executable path including spaces and Unicode");
            key.SetValue("other", "unrelated");
            Check(WindowsLogin.Access(exe, false, path) == LoginState.Off &&
                WindowsLogin.Access(exe, false, path) == LoginState.Off && key.GetValue(name) == null &&
                key.GetValue("other") as string == "unrelated", "disable only the monitor's own entry");
            key.SetValue(name, "another command");
            Check(WindowsLogin.Access(exe, true, path) == LoginState.Conflict &&
                WindowsLogin.Access(exe, false, path) == LoginState.Conflict &&
                key.GetValue(name) as string == "another command", "preserve a conflicting login item");
            Check(WindowsLogin.Access(@"C:\dotnet.exe", true, path) == LoginState.Unavailable,
                "do not register a runtime host");
        }
        finally { user.DeleteSubKey(path, throwOnMissingSubKey: false); }
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception($"Failed: {name}");
        Console.WriteLine($"PASS {name}");
    }
}
