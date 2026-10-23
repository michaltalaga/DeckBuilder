using System.Text.Json;
using DeckBuilder.Core.Index;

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

    /// <summary>Reads the raw index files of a data folder.</summary>
    public static async Task<(IndexManifest Manifest, IndexDocument Document, IndexMeta Meta)> ReadAsync(string dataDir, CancellationToken ct = default)
    {
        var manifest = await ReadManifestAsync(dataDir, ct);
        IndexDocument doc;
        IndexMeta meta;
        await using (var stream = File.OpenRead(Path.Combine(dataDir, manifest.Cards.Path)))
            doc = IndexBinary.ReadGzip(stream);
        await using (var stream = File.OpenRead(Path.Combine(dataDir, manifest.Meta.Path)))
            meta = await JsonSerializer.DeserializeAsync(stream, IndexJsonContext.Default.IndexMeta, ct) ?? throw new InvalidDataException("meta.json is empty.");
        return (manifest, doc, meta);
    }

    public static async Task<CardIndex> LoadAsync(string dataDir, CancellationToken ct = default)
    {
        var (manifest, doc, meta) = await ReadAsync(dataDir, ct);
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

    /// <summary>Rules text of the cards; empty for indexes built before texts.json.gz existed.</summary>
    public static async Task<CardTexts> LoadTextsAsync(string dataDir, IndexManifest manifest, CancellationToken ct = default)
    {
        if (manifest.Texts.Path.Length == 0) return CardTexts.Empty;
        var path = Path.Combine(dataDir, manifest.Texts.Path);
        if (!File.Exists(path)) return CardTexts.Empty;
        await using var stream = File.OpenRead(path);
        return CardTexts.ReadGzip(stream);
    }
}
