using System.Text.Json;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;

namespace DeckBuilder.DataBuild.Build;

/// <summary>Loads a built index from a data folder (CLI and tests); the browser has its own HTTP loader.</summary>
public static class IndexFiles
{
    public static async Task<IndexManifest> ReadManifestAsync(string dataDir, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(Path.Combine(dataDir, "manifest.json"));
        return await JsonSerializer.DeserializeAsync(stream, IndexJsonContext.Default.IndexManifest, ct)
               ?? throw new InvalidDataException("manifest.json is empty.");
    }

    public static async Task<CardIndex> LoadAsync(string dataDir, CancellationToken ct = default)
    {
        var manifest = await ReadManifestAsync(dataDir, ct);
        IndexDocument doc;
        IndexMeta meta;
        await using (var stream = File.OpenRead(Path.Combine(dataDir, manifest.Cards.Path)))
            doc = await JsonSerializer.DeserializeAsync(stream, IndexJsonContext.Default.IndexDocument, ct) ?? throw new InvalidDataException("cards.json is empty.");
        await using (var stream = File.OpenRead(Path.Combine(dataDir, manifest.Meta.Path)))
            meta = await JsonSerializer.DeserializeAsync(stream, IndexJsonContext.Default.IndexMeta, ct) ?? throw new InvalidDataException("meta.json is empty.");
        var index = CardIndex.Build(doc, meta);
        var idsPath = Path.Combine(dataDir, manifest.PrintingIds.Path);
        if (File.Exists(idsPath)) index.SetPrintingIds(await File.ReadAllBytesAsync(idsPath, ct));
        return index;
    }

    /// <summary>MTG Arena card ids of the index; empty for indexes built before arena-ids.bin existed.</summary>
    public static async Task<ArenaIdMap> LoadArenaIdsAsync(string dataDir, IndexManifest manifest, CancellationToken ct = default)
    {
        if (manifest.ArenaIds.Path.Length == 0) return ArenaIdMap.Empty;
        var path = Path.Combine(dataDir, manifest.ArenaIds.Path);
        return File.Exists(path) ? ArenaIdMap.Parse(await File.ReadAllBytesAsync(path, ct)) : ArenaIdMap.Empty;
    }
}

/// <summary>Printing lookup over the shard files of a data folder, loaded lazily per set.</summary>
public sealed class FilePrintingLookup : IPrintingLookup
{
    private readonly string _versionDir;
    private readonly HashSet<string> _sets;
    private readonly Dictionary<string, Dictionary<string, PrintingEntry>?> _loaded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _byId = new(StringComparer.OrdinalIgnoreCase);

    public FilePrintingLookup(string dataDir, IndexManifest manifest)
    {
        _versionDir = Path.Combine(dataDir, manifest.Version);
        _sets = new HashSet<string>(manifest.Sets, StringComparer.Ordinal);
    }

    public bool HasSet(string setCode) => _sets.Contains(setCode.ToLowerInvariant());

    public bool TryResolve(string setCode, string collectorNumber, out int cardId, out string printingId)
    {
        cardId = -1;
        printingId = "";
        var shard = Load(setCode.ToLowerInvariant());
        if (shard is null || !shard.TryGetValue(collectorNumber, out var entry)) return false;
        cardId = entry.C;
        printingId = entry.P;
        return true;
    }

    public bool TryResolveId(string scryfallId, out int cardId) => _byId.TryGetValue(scryfallId, out cardId);

    /// <summary>Preloads the shards of the given sets so Scryfall ids can be resolved.</summary>
    public void Preload(IEnumerable<string> setCodes)
    {
        foreach (var set in setCodes.Distinct(StringComparer.OrdinalIgnoreCase)) Load(set.ToLowerInvariant());
    }

    private Dictionary<string, PrintingEntry>? Load(string set)
    {
        if (_loaded.TryGetValue(set, out var cached)) return cached;
        Dictionary<string, PrintingEntry>? shard = null;
        var path = Path.Combine(_versionDir, "printings", set + ".json");
        if (_sets.Contains(set) && File.Exists(path))
        {
            shard = JsonSerializer.Deserialize(File.ReadAllBytes(path), IndexJsonContext.Default.DictionaryStringPrintingEntry);
            if (shard is not null)
                foreach (var entry in shard.Values) _byId.TryAdd(entry.P, entry.C);
        }
        _loaded[set] = shard;
        return shard;
    }
}
