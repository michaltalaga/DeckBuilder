using DeckBuilder.DataBuild.Config;
using DeckBuilder.DataBuild.Scryfall;

namespace DeckBuilder.DataBuild.Tagging;

public sealed class OracleTagsResult
{
    /// <summary>oracle_id → tag ids from the community tagger.</summary>
    public required Dictionary<string, HashSet<int>> ByOracle { get; init; }
    public required List<string> UnknownSlugs { get; init; }
    public required Dictionary<string, int> HitsPerSlug { get; init; }
    public required int TagsInFile { get; init; }
}

/// <summary>Reads Scryfall's oracle_tags bulk file and maps the configured slugs (optionally with descendants) to tag ids.</summary>
public static class OracleTagsMerger
{
    public static async Task<OracleTagsResult> LoadAsync(string path, IReadOnlyList<OracleTagMapEntry> map, IReadOnlyDictionary<string, int> tagIds, CancellationToken ct)
    {
        // Pass 1: headers only, to resolve slugs and child relations.
        var byId = new Dictionary<string, ScryfallTagHeader>();
        var bySlug = new Dictionary<string, ScryfallTagHeader>(StringComparer.OrdinalIgnoreCase);
        await foreach (var header in JsonlReader.ReadAsync(path, ScryfallJsonContext.Default.ScryfallTagHeader, ct))
        {
            byId[header.Id] = header;
            if (!bySlug.ContainsKey(header.Slug)) bySlug[header.Slug] = header;
        }

        // Which tag ids does each Scryfall tag id feed, and with which minimum weight?
        var wanted = new Dictionary<string, List<(int TagId, int MinWeight)>>();
        var unknown = new List<string>();
        var hits = new Dictionary<string, int>();
        foreach (var entry in map)
        {
            if (!bySlug.TryGetValue(entry.Slug, out var root))
            {
                unknown.Add(entry.Slug);
                continue;
            }
            hits[entry.Slug] = 0;
            var tagId = tagIds[entry.Tag];
            var minWeight = ConfigLoader.ParseWeight(entry.MinWeight);
            var queue = new Queue<string>();
            var seen = new HashSet<string>();
            queue.Enqueue(root.Id);
            while (queue.Count > 0)
            {
                var id = queue.Dequeue();
                if (!seen.Add(id)) continue;
                if (!wanted.TryGetValue(id, out var list)) wanted[id] = list = new List<(int, int)>();
                list.Add((tagId, minWeight));
                if (entry.IncludeChildren && byId.TryGetValue(id, out var h) && h.ChildIds is not null)
                    foreach (var child in h.ChildIds) queue.Enqueue(child);
            }
        }

        // Pass 2: taggings of the wanted tags only.
        var result = new Dictionary<string, HashSet<int>>();
        var tagsInFile = 0;
        await foreach (var tag in JsonlReader.ReadAsync(path, ScryfallJsonContext.Default.ScryfallTag, ct))
        {
            tagsInFile++;
            if (!wanted.TryGetValue(tag.Id, out var targets) || tag.Taggings is null) continue;
            foreach (var tagging in tag.Taggings)
            {
                if (tagging.OracleId is null) continue;
                var weight = ConfigLoader.ParseWeight(tagging.Weight ?? "median");
                foreach (var (tagId, minWeight) in targets)
                {
                    if (weight < minWeight) continue;
                    if (!result.TryGetValue(tagging.OracleId, out var set)) result[tagging.OracleId] = set = new HashSet<int>();
                    if (set.Add(tagId)) hits[tag.Slug] = hits.GetValueOrDefault(tag.Slug) + 1;
                }
            }
        }

        return new OracleTagsResult { ByOracle = result, UnknownSlugs = unknown, HitsPerSlug = hits, TagsInFile = tagsInFile };
    }
}
