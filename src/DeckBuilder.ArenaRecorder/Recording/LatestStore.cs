using System.Globalization;
using System.Text.Json;

namespace DeckBuilder.ArenaRecorder.Recording;

/// <summary>
/// latest/*.json: the newest known state of the account across all sessions. A file is only
/// replaced by data at least as new as what it holds, so importing an old log never rolls it back.
/// Writes are collected and done on <see cref="Flush"/>.
/// </summary>
public sealed class LatestStore(string directory)
{
    private readonly Dictionary<string, DateTimeOffset?> _times = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _pending = new(StringComparer.Ordinal);

    public string Directory => directory;

    public void Set(string name, string session, DateTimeOffset? time, Action<Utf8JsonWriter> writeProperties)
    {
        if (!IsNewer(name, time)) return;
        _times[name] = time;
        _pending[name] = JsonFiles.ToBytes(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schema", 1);
            writer.WriteString("session", session);
            writer.WriteTime("time", time);
            writeProperties(writer);
            writer.WriteEndObject();
        }, indented: true);
    }

    public void Flush()
    {
        if (_pending.Count == 0) return;
        System.IO.Directory.CreateDirectory(directory);
        foreach (var (name, bytes) in _pending)
        {
            var path = Path.Combine(directory, name + ".json");
            File.WriteAllBytes(path + ".tmp", bytes);
            File.Move(path + ".tmp", path, overwrite: true);
        }
        _pending.Clear();
    }

    private bool IsNewer(string name, DateTimeOffset? time)
    {
        if (!_times.TryGetValue(name, out var current))
        {
            current = ReadTime(Path.Combine(directory, name + ".json"), out var exists);
            if (!exists) return true;
            _times[name] = current;
        }
        return current is null || time is not null && time >= current;
    }

    private static DateTimeOffset? ReadTime(string path, out bool exists)
    {
        exists = File.Exists(path);
        if (!exists) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            return doc.RootElement.TryGetProperty("time", out var time) && time.ValueKind == JsonValueKind.String
                ? DateTimeOffset.Parse(time.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)
                : null;
        }
        catch (Exception e) when (e is JsonException or FormatException or IOException)
        {
            return null;
        }
    }
}
