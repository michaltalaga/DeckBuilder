using System.CommandLine;
using System.Globalization;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Reporting;
using DeckBuilder.Core.Workflow;
using DeckBuilder.DataBuild.Build;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var configOption = new Option<string>("--config") { Description = "Config folder (tags.yaml, archetypes/)", DefaultValueFactory = _ => FindConfigDir() };
var dataOption = new Option<string>("--data") { Description = "Built index folder (contains manifest.json)", DefaultValueFactory = _ => "artifacts/data" };
var langOption = new Option<string>("--lang") { Description = "en or pl", DefaultValueFactory = _ => "en" };

// data build
var outOption = new Option<string>("--out") { Description = "Output folder for the index", DefaultValueFactory = _ => "artifacts/data" };
var cacheOption = new Option<string>("--cache") { Description = "Scryfall bulk cache folder", DefaultValueFactory = _ => ".cache/scryfall" };
var forceOption = new Option<bool>("--force") { Description = "Re-download bulk files even when up to date" };
var offlineOption = new Option<bool>("--offline") { Description = "Never touch the network; use cached bulk files" };
var keepOldOption = new Option<bool>("--keep-old") { Description = "Keep previous index versions in the output folder" };
var buildCommand = new Command("build", "Download Scryfall bulk data and build the static card index") { outOption, cacheOption, configOption, forceOption, offlineOption, keepOldOption };
buildCommand.SetAction(async (parseResult, ct) =>
{
    var options = new BuildOptions
    {
        OutDir = parseResult.GetValue(outOption)!,
        CacheDir = parseResult.GetValue(cacheOption)!,
        ConfigDir = parseResult.GetValue(configOption)!,
        Force = parseResult.GetValue(forceOption),
        Offline = parseResult.GetValue(offlineOption),
        KeepOld = parseResult.GetValue(keepOldOption),
    };
    var report = await new IndexBuilder(options, Console.Out).RunAsync(ct);
    Console.WriteLine();
    Console.WriteLine($"version: {report.Version}");
    Console.WriteLine($"printings: {report.PrintingsSeen} seen, {report.Printings} kept; cards: {report.Cards}");
    foreach (var (reason, n) in report.Skipped.OrderByDescending(kv => kv.Value)) Console.WriteLine($"  skipped {reason}: {n}");
    Console.WriteLine($"tags: {report.RuleHits} rule hits, {report.TaggerHits} Tagger hits, {report.CardsWithTags} cards with tags");
    foreach (var (tag, n) in report.HitsPerTag.OrderBy(kv => kv.Key, StringComparer.Ordinal)) Console.WriteLine($"  {tag}: {n}");
    foreach (var (slug, n) in report.HitsPerSlug.OrderBy(kv => kv.Key, StringComparer.Ordinal)) Console.WriteLine($"  tagger {slug}: {n}");
    if (report.UnknownSlugs.Count > 0) Console.WriteLine($"unknown Tagger slugs: {string.Join(", ", report.UnknownSlugs)}");
    Console.WriteLine($"image urls: {report.ImageUrlMismatches} mismatches of {report.ImageUrlChecked}");
    Console.WriteLine($"arena ids: {report.ArenaIds} mapped ({report.ArenaIdsFromRebalanced} rebalanced A- cards mapped by name)");
    return 0;
});
var dataCommand = new Command("data", "Card index maintenance") { buildCommand };

// card <name>
var nameArgument = new Argument<string>("name") { Description = "Card name" };
var cardCommand = new Command("card", "Show a card's index entry and tags with provenance") { nameArgument, dataOption, langOption };
cardCommand.SetAction(async (parseResult, ct) =>
{
    var index = await IndexFiles.LoadAsync(parseResult.GetValue(dataOption)!, ct);
    var lang = ParseLang(parseResult.GetValue(langOption));
    var key = NameKey.Normalize(parseResult.GetValue(nameArgument));
    var cards = index.FindByName(key);
    if (cards.Count == 0) cards = index.FindByFaceName(key);
    if (cards.Count == 0)
    {
        Console.WriteLine("not found");
        return 1;
    }
    foreach (var card in cards)
    {
        Console.WriteLine($"{card.Name} {card.ManaCostText} · {card.TypeLine} · mv {card.EffectiveMv} · {Colors.ToCode(card.Colors)} (identity {Colors.ToCode(card.Identity)}) · {card.Rarity} · rank {card.EdhrecRank} · {card.Set.ToUpperInvariant()} {card.CollectorNumber} · roles {card.Roles}");
        foreach (var hit in card.Tags)
            Console.WriteLine($"  {index.GetTag(hit.TagId)?.Key ?? hit.TagId.ToString(CultureInfo.InvariantCulture)} — {Texts.TagProvenance(hit, index, lang)}");
    }
    return 0;
});

// suggest <csv>
var csvArgument = new Argument<string>("csv") { Description = "Collection export (Archidekt, Moxfield, ManaBox, simple CSV, text list or MTG Arena Player.log)" };
var formatOption = new Option<string?>("--format") { Description = "Legality filter: standard, pioneer, modern, legacy, vintage, pauper" };
var providerOption = new Option<string>("--provider") { Description = "auto, archidekt, moxfield, manabox, simple, text, arena", DefaultValueFactory = _ => "auto" };
var reportOutOption = new Option<string?>("--out") { Description = "Folder for Markdown reports and export files" };
var topOption = new Option<int>("--top") { Description = "How many decks to build", DefaultValueFactory = _ => 12 };
var suggestCommand = new Command("suggest", "Rank archetypes for a collection and build the decks you can play") { csvArgument, dataOption, langOption, formatOption, providerOption, reportOutOption, topOption };
suggestCommand.SetAction(async (parseResult, ct) =>
{
    var dataDir = parseResult.GetValue(dataOption)!;
    var lang = ParseLang(parseResult.GetValue(langOption));
    Format? format = null;
    if (parseResult.GetValue(formatOption) is { } formatKey)
    {
        if (!Formats.TryParse(formatKey, out var parsed))
        {
            Console.Error.WriteLine($"unknown format '{formatKey}'");
            return 2;
        }
        format = parsed;
    }

    var index = await IndexFiles.LoadAsync(dataDir, ct);
    var manifest = await IndexFiles.ReadManifestAsync(dataDir, ct);
    var text = await File.ReadAllTextAsync(parseResult.GetValue(csvArgument)!, ct);
    var parsedCollection = ProviderDetector.Parse(text, parseResult.GetValue(providerOption));
    if (parsedCollection.Error is not null)
    {
        Console.Error.WriteLine($"could not read the collection: {parsedCollection.Error}");
        return 2;
    }
    var lookup = new FilePrintingLookup(dataDir, manifest);
    lookup.Preload(parsedCollection.Rows.Where(r => r.SetCode is not null).Select(r => r.SetCode!));
    var arenaIds = await IndexFiles.LoadArenaIdsAsync(dataDir, manifest, ct);
    var collection = new CollectionMatcher(index, lookup, arenaIds).Match(parsedCollection.Rows);
    var r = collection.Report;
    Console.WriteLine($"provider: {parsedCollection.ProviderName}; rows: {r.TotalRows}; matched: {r.MatchedRows} rows / {r.MatchedCards} cards / {r.MatchedCopies} copies; fuzzy: {r.Fuzzy.Count}; unmatched: {r.Unmatched.Count}; excluded: {r.Excluded.Count}");
    if (parsedCollection.Arena is { } arena)
    {
        Console.WriteLine(arena.Snapshot
            ? $"arena: full collection snapshot in the log, {arena.SnapshotCards} distinct cards"
            : $"arena: no collection dump in the log (Arena stopped logging it in 2021); cards come from {arena.Decks} decks and {arena.CardPools} card pools"
              + (arena.DeckNames.Count > 0 ? $": {string.Join(", ", arena.DeckNames)}" : ""));
    }
    foreach (var m in r.ByMethod.OrderBy(kv => kv.Key)) Console.WriteLine($"  {m.Key}: {m.Value}");
    foreach (var fz in r.Fuzzy) Console.WriteLine($"  fuzzy line {fz.Line}: '{fz.RawName}' -> {fz.Card.Name} (d={fz.Distance})");
    foreach (var u in r.Unmatched) Console.WriteLine($"  unmatched line {u.Line}: '{u.Name}' x{u.Quantity}" + (u.Suggestion is null ? "" : $" (did you mean {u.Suggestion}?)"));

    var engine = new DeckEngine(index);
    var result = engine.AnalyzeAll(collection, format, parseResult.GetValue(topOption));
    Console.WriteLine();
    Console.WriteLine(MarkdownReportRenderer.RenderRanking(result.Ranked, index, lang));

    var outDir = parseResult.GetValue(reportOutOption);
    if (outDir is not null) Directory.CreateDirectory(outDir);
    foreach (var f in result.Ranked)
    {
        if (!result.Decks.TryGetValue(f.Unit.Id, out var deck)) continue;
        var markdown = MarkdownReportRenderer.Render(deck, index, lang);
        if (outDir is null)
        {
            Console.WriteLine(markdown);
            continue;
        }
        await File.WriteAllTextAsync(Path.Combine(outDir, deck.Id + ".md"), markdown, ct);
        await File.WriteAllTextAsync(Path.Combine(outDir, deck.Id + ".moxfield.txt"), DeckExporter.Export(deck, ExportFormat.Moxfield), ct);
        await File.WriteAllTextAsync(Path.Combine(outDir, deck.Id + ".archidekt.txt"), DeckExporter.Export(deck, ExportFormat.Archidekt), ct);
        Console.WriteLine($"{deck.Id}: feasibility {f.Score:0.0}, coherence {deck.Coherence.Total:0.0}, {deck.TotalCards} cards, {deck.Warnings.Count} warnings -> {outDir}");
    }
    return 0;
});

var root = new RootCommand("DeckBuilder: what can you build from the cards you own?") { dataCommand, cardCommand, suggestCommand };
return await root.Parse(args).InvokeAsync();

static Language ParseLang(string? value) => string.Equals(value, "pl", StringComparison.OrdinalIgnoreCase) ? Language.Pl : Language.En;

static string FindConfigDir()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null)
    {
        var candidate = Path.Combine(dir.FullName, "config");
        if (File.Exists(Path.Combine(candidate, "tags.yaml"))) return candidate;
        dir = dir.Parent;
    }
    return "config";
}
