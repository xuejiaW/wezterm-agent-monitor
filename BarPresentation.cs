using System.ComponentModel;
using System.Text.Json.Serialization;

namespace WezTermAgentMonitor;

internal enum Group { Pending, Working, Idle, Other, Stale }

internal sealed record DetailRow(ActivationTarget Target, string Title, string Subtitle, string Color,
    string Hint, Group Group, long? Since, bool Unread, string Status, long? Finished, string Header = "") : INotifyPropertyChanged
{
    public bool IsWorking => Status == "working";
    public bool ShowHeader => Header.Length > 0;
    public string Badge => UiText.Unread;
    [JsonIgnore] public string Time { get; private set; } = "";
    public event PropertyChangedEventHandler? PropertyChanged;

    // Keep row controls and scroll position intact while only their clocks change.
    public void Tick(long now)
    {
        var time = Since is long at ? Duration(now - at) : "";
        if (Status is "idle" or "completed" && Finished is long end)
            time = string.Format(UiText.FinishedAgo, Duration(now - end));
        if (time == Time) return;
        Time = time;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Time)));
    }

    private static string Duration(long seconds) => seconds switch
    {
        >= 86400 => $"{seconds / 86400}{UiText.DurationDay} {seconds % 86400 / 3600}{UiText.DurationHour}",
        >= 3600 => $"{seconds / 3600}{UiText.DurationHour} {seconds % 3600 / 60}{UiText.DurationMinute}",
        >= 60 => $"{seconds / 60}{UiText.DurationMinute} {seconds % 60}{UiText.DurationSecond}",
        _ => $"{Math.Max(0, seconds)}{UiText.DurationSecond}"
    };
}

internal sealed record Counts(int Waiting, int Working, int Idle, int Terminals, int Stale, int Unread, int Approval = 0, int Errors = 0);

internal sealed record BarPresentation(DisplayTab[] Tabs, Counts Counts, DetailRow[] Details)
{
    private const string InactiveColor = "#5c6370";

    // Give the small indicators enough contrast on white while retaining custom bridge colors.
    internal static string IndicatorColor(string color, bool light) => !light ? color : color.ToUpperInvariant() switch
    {
        "#E5C07B" => "#AD7900", "#98C379" => "#178456", "#61AFEF" => "#3174CA",
        "#FF994C" => "#CD5800", "#FF697A" => "#C9344B", "#D997EB" => "#9348B3",
        "#9099A8" => "#697383", "#E58C83" => "#BA5851", _ => color
    };

    public static BarPresentation Build(IReadOnlyList<(StatusSnapshot Snapshot, bool Stale)> snapshots,
        PaneTracker tracker, AppSettings settings, bool pendingOnly, bool light = false)
    {
        var tabs = new List<DisplayTab>();
        var rows = new List<DetailRow>();
        int waiting = 0, working = 0, idle = 0, terminals = 0, expired = 0, unread = 0, approvals = 0, errors = 0;
        var multiple = snapshots.Count > 1;
        var severalPublishers = snapshots.Select(s => s.Snapshot.PublisherId).Distinct().Skip(1).Any();
        foreach (var (snapshot, stale) in snapshots)
        {
            var window = (severalPublishers ? $"{snapshot.PublisherId}/" : "") + snapshot.WindowId;
            var context = $"{snapshot.Workspace} · {UiText.Window} {window}".TrimStart(' ', '·');
            foreach (var tab in snapshot.Tabs.Where(settings.Appearance.Includes))
            {
                var title = DisplayTitle(tab);
                var target = new ActivationTarget(snapshot.PublisherId, snapshot.SessionId, snapshot.WindowId, tab.TabId);
                var location = $"{context} · {tab.Index}: {title}";
                var gesture = settings.Interaction;
                string Hint(string text, bool pane = false)
                {
                    if (stale) return text + "\n" + UiText.StatusOutdated;
                    if (!gesture.ClickToActivate) return text;
                    if (tab.TabId == null || string.IsNullOrEmpty(snapshot.SessionId)) return text + "\n" + UiText.UpdateBridge;
                    return text + "\n" + UiText.Gesture(pane ? UiText.PaneHint : UiText.TabHint, gesture.Modifier);
                }

                var dots = new List<DisplayDot>();
                foreach (var pane in tab.Panes.Count > 0 ? tab.Panes : [new PaneSnapshot()])
                {
                    var activity = stale ? null : tracker.Get(snapshot, pane);
                    var hasUnread = activity?.Unread == true;
                    var status = stale ? "stale" : pane.Status;
                    var group = status switch
                    {
                        "approval" or "question" or "waiting" or "error" => Group.Pending,
                        "working" => Group.Working, "idle" or "completed" or "interrupted" => Group.Idle,
                        "stale" => Group.Stale, _ => Group.Other
                    };
                    switch (group)
                    {
                        case Group.Pending when status == "approval": approvals++; break;
                        case Group.Pending when status == "error": errors++; break;
                        case Group.Pending: waiting++; break;
                        case Group.Working: working++; break;
                        case Group.Idle: idle++; break;
                        case Group.Stale: expired++; break;
                        default: terminals++; break;
                    }
                    if (hasUnread) unread++;
                    var type = pane.AgentType?.ToLowerInvariant() switch
                    {
                        "codex" => "Codex", "claude" => "Claude Code",
                        null or "" => pane.PaneId == null && pane.Status == "inactive" ? UiText.Terminal : UiText.Agent,
                        _ => pane.AgentType
                    };
                    var identity = pane.PaneId is int id ? $"{type} · {UiText.Pane} {id}" : type;
                    var label = status switch
                    {
                        "approval" => UiText.Approval, "question" => UiText.Question, "error" => UiText.Failed,
                        "completed" => UiText.Completed, "interrupted" => UiText.Interrupted,
                        "waiting" => UiText.Waiting, "working" => UiText.Working, "idle" => UiText.Idle,
                        "stale" => UiText.StatusOutdated, _ => UiText.AgentNotDetected
                    };
                    var color = status switch
                    {
                        "stale" => InactiveColor, "approval" => "#FF994C", "question" => "#E5C07B",
                        "error" => "#FF697A", "completed" or "interrupted" => "#61AFEF",
                        "working" when pane.Resolved != null => "#98C379",
                        "idle" when pane.Resolved != null => "#61AFEF",
                        _ => SafeColor(pane.Color)
                    };
                    color = IndicatorColor(color, light);
                    var source = pane.FromHook ? "Hook" : pane.Resolved != null ? UiText.TerminalSignal : "Agent Deck";
                    var hint = Hint($"{location}\n{identity} · {label} · {source}" + (hasUnread ? " · " + UiText.Unread : ""),
                        pane.PaneId.HasValue);
                    dots.Add(new DisplayDot(color, hint, pane.PaneId, status == "working"));
                    var subtitle = $"{tab.Index} · {identity}";
                    if (group == Group.Pending || status is "completed" or "interrupted") subtitle = $"{label} · {subtitle}";
                    if (multiple) subtitle += $" · {context}";
                    if (hasUnread && group == Group.Idle) group = Group.Pending;
                    rows.Add(new DetailRow(target with { PaneId = pane.PaneId }, title, subtitle, color, hint,
                        group, activity?.Since, hasUnread, status, activity?.Finished));
                }

                var index = multiple ? $"{window} · {tab.Index}:" : $"{tab.Index}:";
                tabs.Add(new DisplayTab(index, title, dots, target, stale, Hint(location)));
            }
        }

        var counts = new Counts(waiting, working, idle, terminals, expired, unread, approvals, errors);
        var details = rows.Where(row => !pendingOnly || row.Group == Group.Pending || row.Unread)
            .OrderBy(row => row.Group).ThenBy(row => row.Status is "waiting" or "approval" or "question" or "error" ? 0 : 1)
            .ThenBy(row => row.Since ?? long.MaxValue)
            .GroupBy(row => row.Group).SelectMany(group =>
            {
                var name = group.Key switch
                {
                    Group.Pending => UiText.Pending, Group.Working => UiText.Working, Group.Idle => UiText.Idle,
                    Group.Stale => UiText.Outdated, _ => UiText.Others
                };
                return group.Select((row, index) => index == 0 ? row with { Header = $"{name}  ·  {group.Count()}" } : row);
            });
        return new BarPresentation(tabs.ToArray(), counts, details.ToArray());
    }

    private static string DisplayTitle(TabSnapshot tab)
    {
        var title = tab.Title;
        // Codex repaints a Braille spinner faster than the snapshot cadence.
        // Only remove it from a pane-derived title, never from a named tab.
        if (tab.TitlePaneId is int source && title is { Length: >= 2 } &&
            "⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏".Contains(title[0]) && char.IsWhiteSpace(title[1]) &&
            tab.Panes.Any(p => p.PaneId == source && p.AgentType == "codex"))
            title = title[2..].TrimStart();
        return string.IsNullOrWhiteSpace(title) ? UiText.Terminal : title;
    }

    private static string SafeColor(string value) =>
        value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit) ? value : InactiveColor;
}
