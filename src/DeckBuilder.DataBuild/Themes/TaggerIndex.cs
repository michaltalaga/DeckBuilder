using DeckBuilder.DataBuild.Config;
using DeckBuilder.DataBuild.Scryfall;

namespace DeckBuilder.DataBuild.Themes;

/// <summary>Every Scryfall Tagger oracle tag with the cards it tags (weak taggings left out), for deriving themes.</summary>
public sealed class TaggerIndex
{
    private readonly Dictionary<string, HashSet<string>> _oraclesBySlug;
    private readonly Dictionary<string, string[]> _childSlugs;

    public TaggerIndex(Dictionary<string, HashSet<string>> oraclesBySlug, Dictionary<string, string[]> childSlugs)
    {
        _oraclesBySlug = oraclesBySlug;
        _childSlugs = childSlugs;
    }

    public IEnumerable<string> Slugs => _oraclesBySlug.Keys;

    public static async Task<TaggerIndex> LoadAsync(string path, CancellationToken ct)
    {
        var bySlug = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var slugById = new Dictionary<string, string>(StringComparer.Ordinal);
        var childIds = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var minWeight = ConfigLoader.ParseWeight("median");
        await foreach (var tag in JsonlReader.ReadAsync(path, ScryfallJsonContext.Default.ScryfallTag, ct))
        {
            if (!string.Equals(tag.Type, "oracle", StringComparison.Ordinal) && tag.Type is not null) continue;
            slugById[tag.Id] = tag.Slug;
            childIds[tag.Slug] = tag.ChildIds ?? [];
            if (!bySlug.TryGetValue(tag.Slug, out var oracles)) bySlug[tag.Slug] = oracles = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in tag.Taggings ?? [])
                if (t.OracleId is { } id && ConfigLoader.ParseWeight(t.Weight ?? "median") >= minWeight) oracles.Add(id);
        }
        var childSlugs = childIds.ToDictionary(kv => kv.Key, kv => kv.Value.Select(id => slugById.GetValueOrDefault(id)).OfType<string>().ToArray(), StringComparer.Ordinal);
        return new TaggerIndex(bySlug, childSlugs);
    }

    /// <summary>Oracle ids tagged <paramref name="slug"/>, with the cards of its descendant tags when <paramref name="withChildren"/>.</summary>
    public HashSet<string> Oracles(string slug, bool withChildren)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>([slug]);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (queue.Count > 0)
        {
            var s = queue.Dequeue();
            if (!seen.Add(s)) continue;
            if (_oraclesBySlug.TryGetValue(s, out var oracles)) result.UnionWith(oracles);
            if (withChildren && _childSlugs.TryGetValue(s, out var children))
                foreach (var c in children) queue.Enqueue(c);
        }
        return result;
    }

    public int Count(string slug) => _oraclesBySlug.TryGetValue(slug, out var o) ? o.Count : 0;
}
