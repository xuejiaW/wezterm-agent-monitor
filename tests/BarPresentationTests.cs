using WezTermAgentMonitor;

internal static class BarPresentationTests
{
    public static void Run()
    {
        CheckSpinner();
        var tracker = new PaneTracker();
        var settings = new AppSettings();
        var tab = new TabSnapshot { TabId = 5, Title = new string('长', 400), Index = 1 };
        var snapshot = new StatusSnapshot
        {
            WindowId = 0, PublisherId = "10", SessionId = "a", Workspace = "work", Tabs = [tab], UpdatedAt = 100
        };
        BarPresentation Render(bool pending = false) =>
            BarPresentation.Build([(snapshot, false)], tracker, settings, pending);

        Check(settings.Appearance.Layout == BarLayout.Standard && Render().Counts == new Counts(0, 0, 0, 1, 0, 0),
            "default standard layout separates empty terminals");
        Check(BarPresentation.Build([], tracker, settings, false).Details.Length == 0, "no windows");
        tab.Panes.Add(new PaneSnapshot { PaneId = 2, Status = "waiting", AgentType = "codex" });
        tracker.Observe([(snapshot, false)], 100);
        var one = Render();
        Check(one.Counts.Waiting == 1 && one.Details.Single().Target.PaneId == 2 &&
            one.Details.Single().Hint.Contains(tab.Title), "single waiting pane with full long name on hover");

        tab.Panes.Insert(0, new PaneSnapshot { PaneId = 0, Status = "waiting", AgentType = "claude" });
        tab.Panes.AddRange(Enumerable.Range(3, 14).Select(i => new PaneSnapshot
        {
            PaneId = i, Status = i % 2 == 0 ? "working" : "idle"
        }));
        snapshot.UpdatedAt = 103;
        tracker.Observe([(snapshot, false)], 103);
        var many = Render();
        Check(many.Counts == new Counts(2, 7, 7, 0, 0, 0) && many.Tabs.Single().Dots.Count == 16 &&
            many.Details.Length == 16, "counts and overflow details are per agent, not per tab");
        Check(Render(true).Details.Select(x => x.Target.PaneId).SequenceEqual([2, 0]),
            "pending filter sorts longest wait first");
        tab.Panes.Single(p => p.PaneId == 4).Status = "idle";
        snapshot.UpdatedAt++;
        tracker.Observe([(snapshot, false)], 104);
        var finished = Render(true).Details.Last();
        finished.Tick(170);
        Check(finished.Unread && finished.Target.PaneId == 4 && finished.Time.Length > 0 &&
            Render().Counts.Unread == 1, "unread completion appears in pending with elapsed time");
        var other = new StatusSnapshot
        {
            PublisherId = "20", WindowId = 0, SessionId = "b", Workspace = "home", Tabs = [tab]
        };
        var mixed = BarPresentation.Build([(snapshot, false), (other, true)], tracker, settings, false);
        Check(mixed.Counts.Waiting == 2 && mixed.Counts.Stale == 16 && mixed.Counts.Unread == 1,
            "stale peer cannot inflate live agent counts");
        Check(mixed.Tabs[0].IndexLabel != mixed.Tabs[1].IndexLabel &&
            mixed.Tabs[1].Dots[0].Label.Contains("home") && mixed.Tabs[0].Dots[0].Label.Contains("Claude Code"),
            "same local IDs have distinct labels and workspace and agent hints");
        Check(mixed.Details.Where(r => r.Group == Group.Stale).All(r => r.Subtitle.StartsWith(UiText.StatusOutdated)) &&
            mixed.Details.Any(r => r.Subtitle.StartsWith(UiText.Working)), "status remains readable without color");
        snapshot.ViewedPaneId = 4;
        snapshot.UpdatedAt++;
        tracker.Observe([(snapshot, false)], 105);
        Check(Render(true).Details.Length == 2, "viewing completed pane removes it from pending");
    }

    private static void CheckSpinner()
    {
        var pane = new PaneSnapshot { PaneId = 0, AgentType = "codex", Status = "working" };
        var tab = new TabSnapshot { Title = "⠙ Task", TitlePaneId = 0, Panes = [pane] };
        var snapshot = new StatusSnapshot { Tabs = [tab] };
        BarPresentation Render(bool stale = false) =>
            BarPresentation.Build([(snapshot, stale)], new PaneTracker(), new AppSettings(), false);

        var model = Render();
        Check(model.Tabs.Single().Title == "Task" && model.Details.Single().Title == "Task" &&
            model.Tabs.Single().Dots.Single().IsWorking && model.Details.Single().IsWorking,
            "working panes use a local indicator instead of a sampled title frame");
        tab.Title = "⠇ Task";
        Check(Render().Tabs.Single().Hint == model.Tabs.Single().Hint, "spinner frames do not churn tab tooltips");
        Check(!Render(true).Details.Single().IsWorking && !Render(true).Tabs.Single().Dots.Single().IsWorking,
            "stale snapshots stop spinning");
        pane.Status = "waiting";
        Check(!Render().Details.Single().IsWorking && Render().Counts.Working == 0,
            "status rather than title drives animation");
        tab.TitlePaneId = null;
        Check(Render().Tabs.Single().Title == tab.Title, "explicit titles and legacy snapshots stay intact");
        tab.TitlePaneId = 0;
        pane.AgentType = "claude";
        Check(Render().Tabs.Single().Title == tab.Title, "other agents retain their titles");
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception($"Failed: {name}");
        Console.WriteLine($"PASS {name}");
    }
}
