using System.Text.Json;
using System.Text.Json.Nodes;

namespace WezTermAgentMonitor;

// Registration is separate from ordinary settings saves. Never edit trust records.
internal sealed class HookConfig(string path, string agent, string executable)
{
    public static HookConfig User(string agent)
    {
        var codex = agent == "codex";
        var home = Environment.GetEnvironmentVariable(codex ? "CODEX_HOME" : "CLAUDE_CONFIG_DIR");
        if (string.IsNullOrWhiteSpace(home))
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), codex ? ".codex" : ".claude");
        return new HookConfig(Path.Combine(home, codex ? "hooks.json" : "settings.json"), agent, Environment.ProcessPath!);
    }

    private string Command
    {
        get
        {
            var file = executable.Replace('\\', '/');
            if (file.Any(c => !char.IsLetterOrDigit(c) && !"/:._-".Contains(c)))
            {
                if (OperatingSystem.IsWindows())
                {
                    if (file.IndexOfAny(['%', '$', '`', '"', '!']) >= 0) throw new InvalidDataException();
                    file = "\"" + file + "\"";
                }
                else file = "'" + file.Replace("'", "'\\''") + "'";
            }
            return file + " --agent-event " + agent;
        }
    }

    private IEnumerable<string> Events()
    {
        yield return "UserPromptSubmit";
        yield return "PermissionRequest";
        yield return "PreToolUse";
        yield return "PostToolUse";
        yield return "Stop";
        yield return agent == "codex" ? "Interrupt" : "PostToolUseFailure";
    }

    private JsonObject Read(out string original)
    {
        original = File.Exists(path) ? File.ReadAllText(path) : "";
        if (string.IsNullOrWhiteSpace(original)) return new();
        return JsonNode.Parse(original) as JsonObject ?? throw new JsonException();
    }

    private bool Owned(JsonNode? handler) => handler is JsonObject h && h["type"]?.ToString() == "command" &&
        h["command"]?.ToString() == Command;

    public (int Registered, int Total) Registration()
    {
        var config = Read(out _);
        var hooks = config["hooks"]?.AsObject();
        var count = Events().Count(evt => hooks?[evt] is JsonArray groups &&
            groups.Any(group => group?["hooks"] is JsonArray commands && commands.Any(Owned)));
        return (count, Events().Count());
    }

    public void SetRegistered(bool enable)
    {
        var root = Read(out var original);
        if (root["hooks"] == null && !enable) return;
        root["hooks"] ??= new JsonObject();
        var hooks = root["hooks"]!.AsObject();
        var changed = false;
        foreach (var evt in Events())
        {
            if (hooks[evt] == null && !enable) continue;
            hooks[evt] ??= new JsonArray();
            var groups = hooks[evt]!.AsArray();
            var found = false;
            foreach (var group in groups.ToArray())
            {
                if (group?["hooks"] is not JsonArray commands) continue;
                foreach (var command in commands.Where(Owned).ToArray())
                {
                    found = true;
                    if (enable) continue;
                    changed = true;
                    commands.Remove(command);
                    if (commands.Count == 0) groups.Remove(group);
                }
            }
            if (enable && !found)
            {
                var group = new JsonObject
                {
                    ["hooks"] = new JsonArray(new JsonObject
                    {
                        ["type"] = "command", ["command"] = Command, ["async"] = true, ["timeout"] = 3
                    })
                };
                if (evt == "PreToolUse") group["matcher"] = "^(AskUserQuestion|request_user_input)$";
                groups.Add(group);
                changed = true;
            }
            if (groups.Count == 0) hooks.Remove(evt);
        }
        if (!changed) return;
        if (hooks.Count == 0) root.Remove("hooks");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".wam-" + Guid.NewGuid().ToString("N");
        try
        {
            var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options))
            using (var writer = new StreamWriter(stream)) writer.WriteLine(json);
            if (File.Exists(path))
            {
                if (File.ReadAllText(path) != original || new FileInfo(path).LinkTarget != null)
                    throw new IOException("Configuration changed or is a symbolic link.");
                File.Replace(temp, path, temp + ".bak");
            }
            else File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }
}
