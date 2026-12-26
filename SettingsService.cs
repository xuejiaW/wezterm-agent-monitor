using System.Text.Json;
using System.Text.Json.Serialization;

namespace WezTermAgentMonitor;

internal enum SettingsError { None, Invalid, Access }

// Accessed on the UI thread. The bar's existing refresh timer also checks for external edits.
internal sealed class SettingsService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
    private readonly string _path;
    private (DateTime Modified, long Length)? _stamp;
    public AppSettings Current { get; private set; } = new();
    public SettingsError Error { get; private set; }
    public event Action? Changed;

    public SettingsService(string directory)
    {
        _path = Path.Combine(directory, "settings.json");
        if (File.Exists(_path)) Refresh();
        else Save(Current);
    }

    public void Refresh()
    {
        try
        {
            var file = new FileInfo(_path);
            if (!file.Exists) return;
            var stamp = (file.LastWriteTimeUtc, file.Length);
            if (_stamp == stamp) return;
            var json = File.ReadAllText(_path);
            _stamp = stamp;
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, Options);
            if (loaded?.IsValid() != true) throw new JsonException();
            Publish(loaded, SettingsError.None);
        }
        catch (JsonException) { Publish(Current, SettingsError.Invalid); }
        catch (IOException) { Publish(Current, SettingsError.Access); }
        catch (UnauthorizedAccessException) { Publish(Current, SettingsError.Access); }
    }

    public void Save(AppSettings settings)
    {
        if (!settings.IsValid()) throw new ArgumentException(nameof(settings));
        var temp = _path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options) + Environment.NewLine);
            File.Move(temp, _path, overwrite: true);
            _stamp = null;
            Publish(settings, SettingsError.None);
        }
        catch (IOException) { Publish(Current, SettingsError.Access); }
        catch (UnauthorizedAccessException) { Publish(Current, SettingsError.Access); }
    }

    private void Publish(AppSettings settings, SettingsError error)
    {
        if (Current == settings && Error == error) return;
        Current = settings;
        Error = error;
        Changed?.Invoke();
    }
}
