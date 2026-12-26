using System.Text.Json;
using WezTermAgentMonitor;

internal static class SnapshotStoreTests
{
    public static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("wezterm-agent-monitor-tests-");
        try
        {
            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            CheckPublishers(directory.CreateSubdirectory("publishers").FullName, now);
            var store = new SnapshotStore(directory.FullName);
            var snapshotPath = Path.Combine(directory.FullName, "window-1.json");
            var oldPath = Path.Combine(directory.FullName, "window-2.json");
            File.WriteAllText(oldPath, "{}");
            File.SetLastWriteTimeUtc(oldPath, now.AddSeconds(-31));
            store.Heartbeat(now);
            Check(!File.Exists(oldPath), "startup removes abandoned snapshots");

            var listenerPath = Path.Combine(directory.FullName, "listener.txt");
            var listener = File.ReadAllText(listenerPath).Split(' ')[1];
            var snapshot = new StatusSnapshot
            {
                ListenerId = listener,
                WindowId = 1,
                UpdatedAt = new DateTimeOffset(now).ToUnixTimeSeconds(),
                Tabs = [new TabSnapshot { Index = 1, Title = "First" }]
            };
            Write(snapshotPath, snapshot, now);
            var first = store.Read(now).Single().Snapshot;
            Check(ReferenceEquals(first, store.Read(now).Single().Snapshot), "unchanged files reuse parsed snapshots");

            File.WriteAllText(snapshotPath, "{");
            File.SetLastWriteTimeUtc(snapshotPath, now.AddSeconds(1));
            Check(ReferenceEquals(first, store.Read(now).Single().Snapshot), "partial writes retain the last valid snapshot");

            snapshot.Tabs[0].Title = "Ready";
            Write(snapshotPath, snapshot, now.AddSeconds(1));
            Check(store.Read(now).Single().Snapshot.Tabs[0].Title == "Ready", "changed files reload");
            Check(store.Read(now.AddSeconds(6)).Single().Stale, "old status becomes stale");
            Check(store.Read(now.AddSeconds(31)).Count == 0, "expired status leaves the display");

            snapshot.UpdatedAt += 32;
            Write(snapshotPath, snapshot, now.AddSeconds(32));
            Check(!store.Read(now.AddSeconds(32)).Single().Stale, "expired status can be refreshed");
            File.Delete(snapshotPath);
            Check(store.Read(now.AddSeconds(32)).Count == 0, "removed files leave the cache");

            snapshot.ListenerId = "other";
            Write(snapshotPath, snapshot, now.AddSeconds(32));
            Check(store.Read(now.AddSeconds(32)).Count == 0, "other listeners are ignored");

            File.SetLastWriteTimeUtc(listenerPath, now.AddSeconds(32));
            File.WriteAllText(oldPath, "{}");
            File.SetLastWriteTimeUtc(oldPath, now);
            new SnapshotStore(directory.FullName).Heartbeat(now.AddSeconds(32));
            Check(File.Exists(oldPath), "startup preserves files while a previous listener is recent");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void CheckPublishers(string directory, DateTime now)
    {
        var store = new SnapshotStore(directory);
        store.Heartbeat(now);
        var listener = File.ReadAllText(Path.Combine(directory, "listener.txt")).Split(' ')[1];
        var start = new DateTimeOffset(now).ToUnixTimeSeconds();

        void Publish(string publisher, int second, string title, string? listenerId = null)
        {
            var path = Path.Combine(directory, $"window-{publisher}-0.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                listener_id = listenerId ?? listener,
                publisher_id = publisher,
                window_id = 0,
                updated_at = start + second,
                tabs = new[] { new { index = 1, title } }
            }));
            File.SetLastWriteTimeUtc(path, now.AddSeconds(second));
        }

        Publish("200", 0, "B");
        Publish("100", 0, "A");
        Publish("300", 0, "Hidden", "other");
        var initial = store.Read(now);
        Check(initial.Select(item => (item.Snapshot.PublisherId, item.Snapshot.WindowId))
            .SequenceEqual([("100", 0), ("200", 0)]), "same window IDs stay distinct within the active listener");

        Publish("200", 1, "B1");
        Check(store.Read(now.AddSeconds(1)).Select(item => item.Snapshot.Tabs.Single().Title)
            .SequenceEqual(["A", "B1"]), "second publisher updates independently");
        Publish("100", 2, "A2");
        Check(store.Read(now.AddSeconds(2)).Select(item => item.Snapshot.Tabs.Single().Title)
            .SequenceEqual(["A2", "B1"]), "first publisher updates independently");

        Publish("200", 8, "B8");
        Check(store.Read(now.AddSeconds(8)).Select(item => item.Stale)
            .SequenceEqual([true, false]), "only the stopped publisher becomes stale");
        Publish("400", 32, "Restarted");
        Publish("200", 33, "B33");
        Check(store.Read(now.AddSeconds(33)).Select(item => item.Snapshot.Tabs.Single().Title)
            .SequenceEqual(["B33", "Restarted"]), "old publisher expires without affecting its peer or replacement");

        File.WriteAllText(Path.Combine(directory, "window-0.json"), JsonSerializer.Serialize(new
        {
            listener_id = listener, window_id = 0, updated_at = start + 33
        }));
        Check(store.Read(now.AddSeconds(33)).Select(item => item.Snapshot.PublisherId)
            .SequenceEqual(["", "200", "400"]), "legacy snapshots without publisher_id coexist with new snapshots");
    }

    private static void Write(string path, StatusSnapshot snapshot, DateTime modified)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(snapshot));
        File.SetLastWriteTimeUtc(path, modified);
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception($"Failed: {name}");
        Console.WriteLine($"PASS {name}");
    }
}
