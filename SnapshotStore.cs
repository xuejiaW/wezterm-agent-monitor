using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WezTermAgentMonitor;

internal sealed class StatusSnapshot
{
    [JsonPropertyName("listener_id")] public string ListenerId { get; set; } = "";
    [JsonPropertyName("publisher_id")] public string PublisherId { get; set; } = "";
    [JsonPropertyName("session_id")] public string SessionId { get; set; } = "";
    [JsonPropertyName("workspace")] public string Workspace { get; set; } = "";
    [JsonPropertyName("viewed_pane_id")] public int? ViewedPaneId { get; set; }
    [JsonPropertyName("window_id")] public int WindowId { get; set; }
    [JsonPropertyName("updated_at")] public long UpdatedAt { get; set; }
    [JsonPropertyName("tabs")] public List<TabSnapshot> Tabs { get; set; } = [];
}

internal sealed class TabSnapshot
{
    [JsonPropertyName("tab_id")] public int? TabId { get; set; }
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("title_pane_id")] public int? TitlePaneId { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("panes")] public List<PaneSnapshot> Panes { get; set; } = [];
}

internal sealed class PaneSnapshot
{
    [JsonPropertyName("agent_type")] public string? AgentType { get; set; }
    [JsonPropertyName("pane_id")] public int? PaneId { get; set; }
    [JsonPropertyName("status")] public string RawStatus { get; set; } = "inactive";
    [JsonPropertyName("signal")] public string? Signal { get; set; }
    [JsonIgnore] public string? Resolved { get; set; }
    [JsonIgnore] public bool FromHook { get; set; }
    [JsonIgnore] public string Status
    {
        get => Resolved ?? RawStatus;
        set => RawStatus = value;
    }
    [JsonPropertyName("color")] public string Color { get; set; } = "#5c6370";
}

internal sealed record DisplayDot(string Color, string Label, int? PaneId, bool IsWorking);
internal sealed record DisplayTab(string IndexLabel, string Title, IReadOnlyList<DisplayDot> Dots,
    ActivationTarget Target, bool Stale, string Hint);

internal sealed class SnapshotStore(string dataDirectory)
{
    internal const int StaleAfterSeconds = 5;
    internal const int ExpireAfterSeconds = 30;
    private readonly string _listenerPath = Path.Combine(dataDirectory, "listener.txt");
    public string ListenerId { get; } = Guid.NewGuid().ToString("N");
    private Dictionary<string, CachedSnapshot> _files = new(StringComparer.Ordinal);
    private DateTime _nextHeartbeat = DateTime.MinValue;

    public void Heartbeat(DateTime now)
    {
        if (now < _nextHeartbeat) return;
        Directory.CreateDirectory(dataDirectory);
        if (_nextHeartbeat == DateTime.MinValue)
            RemoveAbandonedSnapshots(now.AddSeconds(-ExpireAfterSeconds));
        File.WriteAllText(_listenerPath,
            $"{new DateTimeOffset(now).ToUnixTimeSeconds()} {ListenerId}", Encoding.UTF8);
        _nextHeartbeat = now.AddSeconds(2);
    }

    public IReadOnlyList<(StatusSnapshot Snapshot, bool Stale)> Read(DateTime now)
    {
        if (!Directory.Exists(dataDirectory))
        {
            _files.Clear();
            return [];
        }

        var nowSeconds = new DateTimeOffset(now).ToUnixTimeSeconds();
        var files = new Dictionary<string, CachedSnapshot>(StringComparer.Ordinal);
        var active = new List<(StatusSnapshot Snapshot, bool Stale)>();
        foreach (var file in new DirectoryInfo(dataDirectory).EnumerateFiles("window-*.json"))
        {
            _files.TryGetValue(file.Name, out var previous);
            var cached = ReadFile(file, previous);
            if (cached is null) continue;

            if (cached.Snapshot is { } snapshot)
            {
                var age = nowSeconds - snapshot.UpdatedAt;
                if (age <= ExpireAfterSeconds)
                    active.Add((snapshot, age is < -5 or > StaleAfterSeconds));
                else
                    cached = cached with { Snapshot = null };
            }
            files.Add(file.Name, cached);
        }
        _files = files;
        return active.OrderBy(item => item.Snapshot.PublisherId, StringComparer.Ordinal)
            .ThenBy(item => item.Snapshot.WindowId)
            .ToArray();
    }

    private CachedSnapshot? ReadFile(FileInfo file, CachedSnapshot? previous)
    {
        try
        {
            var modified = file.LastWriteTimeUtc;
            var length = file.Length;
            if (previous?.Modified == modified && previous.Length == length) return previous;

            using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var snapshot = JsonSerializer.Deserialize<StatusSnapshot>(stream);
            return new CachedSnapshot(modified, length, snapshot?.ListenerId == ListenerId ? snapshot : null);
        }
        catch (IOException) { }
        catch (JsonException) { }
        catch (UnauthorizedAccessException) { }
        // A direct writer can still be replacing the contents. Retry on the next poll.
        return previous;
    }

    private void RemoveAbandonedSnapshots(DateTime cutoff)
    {
        // Clean up before publishing our own heartbeat, when an older listener has expired.
        if (File.Exists(_listenerPath) && File.GetLastWriteTimeUtc(_listenerPath) >= cutoff) return;
        foreach (var file in new DirectoryInfo(dataDirectory).EnumerateFiles("window-*.json"))
        {
            if (file.LastWriteTimeUtc >= cutoff) continue;
            try { file.Delete(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public void Stop()
    {
        try { File.Delete(_listenerPath); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed record CachedSnapshot(DateTime Modified, long Length, StatusSnapshot? Snapshot);
}
