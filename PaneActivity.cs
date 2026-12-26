namespace WezTermAgentMonitor;

// Pane IDs are unique within one mux session, even when a pane moves to another tab or window.
internal readonly record struct PaneKey(string Publisher, string Session, int Pane, string? Agent);

internal sealed record PaneActivity(string Status, long Since, long Observed, long? Finished, long? Viewed)
{
    public bool Unread => Finished.HasValue && (Viewed == null || Viewed < Finished);
}

internal sealed class PaneTracker
{
    private readonly Dictionary<PaneKey, PaneActivity> _history = [];

    public PaneActivity? Get(StatusSnapshot snapshot, PaneSnapshot pane) =>
        pane.PaneId is int id ? _history.GetValueOrDefault(new PaneKey(snapshot.PublisherId, snapshot.SessionId, id, pane.AgentType)) : null;

    public void Observe(IReadOnlyList<(StatusSnapshot Snapshot, bool Stale)> snapshots, long now)
    {
        foreach (var (snapshot, stale) in snapshots)
        {
            if (stale || string.IsNullOrEmpty(snapshot.SessionId) || string.IsNullOrEmpty(snapshot.PublisherId)) continue;
            var at = snapshot.UpdatedAt;
            foreach (var pane in snapshot.Tabs.SelectMany(t => t.Panes))
            {
                if (pane.PaneId is not int id) continue;
                var key = new PaneKey(snapshot.PublisherId, snapshot.SessionId, id, pane.AgentType);
                var last = _history.GetValueOrDefault(key);
                if (last != null && (last.Observed > at || last.Observed == at && last.Status == pane.Status)) continue;
                if (last != null && at - last.Observed > SnapshotStore.ExpireAfterSeconds) last = null;

                // Do not invent a completion across a gap in observation. Keep an
                // existing unread marker until this exact pane is actually viewed.
                var continuous = last != null && at - last.Observed <= SnapshotStore.StaleAfterSeconds;
                var since = continuous && last!.Status == pane.Status ? last.Since : at;
                var ended = (pane.Status == "completed" && last?.Status != "completed") ||
                    (continuous && last!.Status == "working" && pane.Status == "idle");
                var finished = ended ? at : last?.Finished;
                var viewed = snapshot.ViewedPaneId == id ? at : last?.Viewed;
                _history[key] = new PaneActivity(pane.Status, since, at, finished, viewed);
            }
        }
        foreach (var entry in _history)
            if (now - entry.Value.Observed > SnapshotStore.ExpireAfterSeconds) _history.Remove(entry.Key);
    }
}
