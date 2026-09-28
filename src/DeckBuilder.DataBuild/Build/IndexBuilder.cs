using System.Diagnostics;
using System.Text.RegularExpressions;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Config;
using DeckBuilder.DataBuild.Rating;
using DeckBuilder.DataBuild.Scryfall;
using DeckBuilder.DataBuild.Tagging;
using DeckBuilder.DataBuild.Themes;

namespace DeckBuilder.DataBuild.Build;

public sealed class BuildOptions
{
    public required string OutDir { get; init; }
    public required string CacheDir { get; init; }
    public required string ConfigDir { get; init; }
    public bool Force { get; init; }
    public bool Offline { get; init; }
    public bool KeepOld { get; init; }
    /// <summary>Optional local bulk files (tests, offline builds): type → path.</summary>
    public Dictionary<string, string>? LocalBulkFiles { get; init; }
    public string? ScryfallUpdatedAt { get; init; }
    /// <summary>Theme thresholds instead of config/themes.yaml (tests with small card pools).</summary>
    public ThemeSettings? Themes { get; init; }
}

public sealed class BuildReport
{
    public string Version { get; set; } = "";
    public int PrintingsSeen { get; set; }
    public int Printings { get; set; }
    public int Cards { get; set; }
    public Dictionary<string, int> Skipped { get; set; } = new();
    public int RuleHits { get; set; }
    public int TaggerHits { get; set; }
    public int CardsWithTags { get; set; }
    public List<string> UnknownSlugs { get; set; } = new();
    public Dictionary<string, int> HitsPerSlug { get; set; } = new();
    public Dictionary<string, int> HitsPerTag { get; set; } = new();
    public int ImageUrlMismatches { get; set; }
    public int ImageUrlChecked { get; set; }
    /// <summary>MTG Arena card ids mapped to an indexed card, and how many of them are "A-" rebalances mapped by name.</summary>
    public int ArenaIds { get; set; }
    public int ArenaIdsFromRebalanced { get; set; }
    /// <summary>Indexed cards with a rating from config/card-ratings.jsonl.</summary>
    public int RatedCards { get; set; }
    /// <summary>Themes derived from card data (see ThemeBuilder).</summary>
    public int Themes { get; set; }
    public TimeSpan Elapsed { get; set; }
}

/// <summary>Builds the static card index from Scryfall bulk data and the config folder.</summary>
public sealed class IndexBuilder
{
    private static readonly Regex ImagePattern = new(@"^https://cards\.scryfall\.io/small/(front|back)/([0-9a-f])/([0-9a-f])/([0-9a-f-]{36})\.jpg", RegexOptions.CultureInvariant);

    private readonly BuildOptions _options;
    private readonly TextWriter _log;

    public IndexBuilder(BuildOptions options, TextWriter log)
    {
        _options = options;
        _log = log;
    }

    public async Task<BuildReport> RunAsync(CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var report = new BuildReport();
        var config = ConfigLoader.Load(_options.ConfigDir);
        _log.WriteLine($"config: {config.Tags.Length} tags, {config.Rules.Length} rules, {config.Archetypes.Length} archetypes");

        string cardsPath;
        string tagsPath;
        var updatedAt = _options.ScryfallUpdatedAt ?? "";
        if (_options.LocalBulkFiles is { } local)
        {
            cardsPath = local["default_cards"];
            tagsPath = local.GetValueOrDefault("oracle_tags") ?? "";
        }
        else
        {
            using var http = new HttpClient();
            var client = new ScryfallBulkClient(http, _options.CacheDir, _log);
            var listing = _options.Offline ? null : await client.TryGetListingAsync(ct);
            var cards = await client.EnsureAsync("default_cards", listing, _options.Force, _options.Offline, ct);
            var tags = await client.EnsureAsync("oracle_tags", listing, _options.Force, _options.Offline, ct);
            cardsPath = cards.Path;
            tagsPath = tags.Path;
            updatedAt = cards.UpdatedAt;
        }

        var processor = new CardProcessor();
        await foreach (var card in JsonlReader.ReadAsync(cardsPath, ScryfallJsonContext.Default.ScryfallCard, ct))
        {
            processor.Add(card);
            if (processor.PrintingsSeen % 25000 == 0) _log.WriteLine($"  read {processor.PrintingsSeen} printings...");
        }
        var cardsList = processor.Finish();
        report.PrintingsSeen = processor.PrintingsSeen;
        report.Printings = processor.Printings.Count;
        report.Cards = cardsList.Count;
        report.Skipped = processor.Skipped;
        _log.WriteLine($"cards: {cardsList.Count} playable oracle cards from {processor.PrintingsSeen} printings");

        var tagger = new RuleTagger(config.CompiledRules);
        OracleTagsResult? taggerTags = null;
        if (tagsPath.Length > 0 && File.Exists(tagsPath))
        {
            taggerTags = await OracleTagsMerger.LoadAsync(tagsPath, config.OracleTagMap, config.TagIds, ct);
            report.UnknownSlugs = taggerTags.UnknownSlugs;
            report.HitsPerSlug = taggerTags.HitsPerSlug;
            foreach (var slug in taggerTags.UnknownSlugs) _log.WriteLine($"warning: oracle-tag-map slug '{slug}' not found in oracle_tags");
            _log.WriteLine($"tagger: {taggerTags.TagsInFile} tags in file, {taggerTags.ByOracle.Count} cards with mapped community tags");
        }

        foreach (var card in cardsList)
        {
            var hits = new Dictionary<int, TagHit>();
            foreach (var rule in tagger.Evaluate(card.ToTaggable()))
            {
                if (!hits.ContainsKey(rule.TagId)) hits[rule.TagId] = new TagHit(rule.TagId, rule.Id, TagSource.Rule);
                report.RuleHits++;
            }
            if (taggerTags is not null && taggerTags.ByOracle.TryGetValue(card.OracleId, out var community))
            {
                foreach (var tagId in community)
                {
                    report.TaggerHits++;
                    hits[tagId] = hits.TryGetValue(tagId, out var existing)
                        ? existing with { Sources = existing.Sources | TagSource.Tagger }
                        : new TagHit(tagId, 0, TagSource.Tagger);
                }
            }
            foreach (var hit in hits.Values.OrderBy(h => h.TagId))
            {
                card.Tags.Add(hit);
                var key = config.Tags[hit.TagId].Key;
                report.HitsPerTag[key] = report.HitsPerTag.GetValueOrDefault(key) + 1;
            }
            if (hits.Count > 0) report.CardsWithTags++;

            if (card.ImageSmall is { } img)
            {
                report.ImageUrlChecked++;
                var m = ImagePattern.Match(img);
                if (!m.Success || !string.Equals(m.Groups[4].Value, card.CanonicalPrintingId, StringComparison.OrdinalIgnoreCase)) report.ImageUrlMismatches++;
            }
        }
        _log.WriteLine($"tags: {report.RuleHits} rule hits, {report.TaggerHits} community hits, {report.CardsWithTags} cards tagged");

        var ratings = RatingsFile.Load(RatingsFile.PathIn(_options.ConfigDir));
        foreach (var card in cardsList)
        {
            if (!ratings.TryGetValue(card.OracleId, out var rating)) continue;
            card.Rating = rating.Rating;
            card.Fit = rating.Fit;
            report.RatedCards++;
        }
        _log.WriteLine($"ratings: {report.RatedCards} of {cardsList.Count} cards rated ({ratings.Count} in {RatingsFile.FileName})");

        var taggerIndex = tagsPath.Length > 0 && File.Exists(tagsPath) ? await TaggerIndex.LoadAsync(tagsPath, ct) : null;
        var themes = ThemeBuilder.Build(cardsList, config, taggerIndex, _options.Themes);
        report.Themes = themes.Archetypes.Count;
        foreach (var kind in themes.Archetypes.GroupBy(a => a.Theme!.Kind).OrderBy(g => g.Key, StringComparer.Ordinal))
            _log.WriteLine($"themes: {kind.Count()} {kind.Key} ({string.Join(", ", kind.Take(12).Select(a => a.Name.En))}{(kind.Count() > 12 ? ", ..." : "")})");
        if (report.ImageUrlChecked > 0 && report.ImageUrlMismatches > report.ImageUrlChecked / 200)
            throw new InvalidOperationException($"Scryfall image URL pattern changed: {report.ImageUrlMismatches} of {report.ImageUrlChecked} canonical printings do not match.");

        var meta = new IndexMeta
        {
            ScryfallUpdatedAt = updatedAt,
            BuiltAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            Tags = [.. config.Tags, .. themes.Tags],
            Rules = [.. config.Rules, .. themes.Rules],
            Formats = Formats.Keys,
            Archetypes = [.. config.Archetypes, .. themes.Archetypes],
            Settings = config.Settings,
        };
        var arenaIds = IndexWriter.BuildArenaIds(cardsList, processor.ArenaPrintings, out var viaRebalanced);
        report.ArenaIds = arenaIds.Count;
        report.ArenaIdsFromRebalanced = viaRebalanced;
        _log.WriteLine($"arena: {arenaIds.Count} Arena card ids mapped, {viaRebalanced} of them rebalanced \"A-\" cards mapped to their paper card");
        var written = await IndexWriter.WriteAsync(_options.OutDir, cardsList, processor.Printings, arenaIds, meta, _options.KeepOld, ct);
        report.Version = written.Version;
        report.Elapsed = watch.Elapsed;
        _log.WriteLine($"index {written.Version} written to {written.VersionDir} in {watch.Elapsed.TotalSeconds:F1}s");
        return report;
    }
}
