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
