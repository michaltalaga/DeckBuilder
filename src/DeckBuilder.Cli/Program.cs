using System.CommandLine;
using System.Globalization;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Reporting;
using DeckBuilder.Core.Workflow;
using DeckBuilder.DataBuild.Build;
using DeckBuilder.DataBuild.Config;
using DeckBuilder.DataBuild.Rating;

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
// data rate
var rateCollectionOption = new Option<string?>("--collection") { Description = "Rate only the cards of this collection export (any supported format); default: every card on MTG Arena" };
var rateBatchOption = new Option<int>("--batch") { Description = "Cards per Claude call", DefaultValueFactory = _ => 40 };
var rateParallelOption = new Option<int>("--parallel") { Description = "Claude calls at a time", DefaultValueFactory = _ => 3 };
var rateLimitOption = new Option<int>("--limit") { Description = "Most cards to rate in this run", DefaultValueFactory = _ => int.MaxValue };
var rateForceOption = new Option<bool>("--force") { Description = "Rate cards again even when config/card-ratings.jsonl has them" };
var rateModelOption = new Option<string>("--model") { Description = "Claude model alias or name", DefaultValueFactory = _ => "opus" };
var rateEffortOption = new Option<string>("--effort") { Description = "low, medium, high, xhigh or max", DefaultValueFactory = _ => "medium" };
var rateClaudeOption = new Option<string>("--claude") { Description = "Path of the claude executable", DefaultValueFactory = _ => "claude" };
var rateCommand = new Command("rate", "Rate cards for constructed play and archetype fit with the Claude Code CLI (your Claude subscription); results go to config/card-ratings.jsonl")
{
    configOption, cacheOption, rateCollectionOption, rateBatchOption, rateParallelOption, rateLimitOption, rateForceOption, rateModelOption, rateEffortOption, rateClaudeOption,
};
rateCommand.SetAction(async (parseResult, ct) =>
{
    var configDir = parseResult.GetValue(configOption)!;
    var config = ConfigLoader.Load(configDir);
    var pool = await CardRater.LoadCardsAsync(parseResult.GetValue(cacheOption)!, Console.Out, ct);
    IReadOnlyList<CollectionRow>? rows = null;
    if (parseResult.GetValue(rateCollectionOption) is { } collectionPath)
    {
        var parsed = ProviderDetector.Parse(await File.ReadAllTextAsync(collectionPath, ct));
        if (parsed.Error is not null)
        {
            Console.Error.WriteLine($"could not read the collection: {parsed.Error}");
            return 2;
        }
        rows = parsed.Rows;
    }
    var candidates = CardRater.SelectCandidates(pool, rows);

    var model = parseResult.GetValue(rateModelOption)!;
    var cli = new ClaudeCli(new ClaudeCliOptions { Command = parseResult.GetValue(rateClaudeOption)!, Model = model, Effort = parseResult.GetValue(rateEffortOption)! });
    // The CLI runs outside the repository so no project instructions or settings reach the prompt.
    var workDir = Directory.CreateTempSubdirectory("deckbuilder-rate-").FullName;
    var systemFile = Path.Combine(workDir, "system.txt");
    await File.WriteAllTextAsync(systemFile, RatingPrompt.System(config.Archetypes), ct);
    var schema = RatingPrompt.Schema(config.Archetypes);

    var rater = new CardRater(new RateOptions
    {
        ConfigDir = configDir,
        CacheDir = parseResult.GetValue(cacheOption)!,
        BatchSize = parseResult.GetValue(rateBatchOption),
        Parallel = parseResult.GetValue(rateParallelOption),
        Limit = parseResult.GetValue(rateLimitOption),
        Force = parseResult.GetValue(rateForceOption),
        Model = model,
    }, Console.Out);
    var report = await rater.RunAsync(candidates, config.Archetypes, (input, token) => cli.RunAsync(systemFile, schema, input, workDir, token), ct);
    try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }

    Console.WriteLine($"rated {report.Rated} of {report.Queued} queued cards ({report.AlreadyRated} were already rated); {report.Missing} missing from answers, {report.FailedBatches} failed batches");
    if (report.StoppedBecause is not null)
    {
        Console.Error.WriteLine($"stopped: {report.StoppedBecause}");
        return 1;
    }
    Console.WriteLine("run `data build --offline` to put the ratings into the index");
    return report.FailedBatches == 0 ? 0 : 1;
});

var dataCommand = new Command("data", "Card index maintenance") { buildCommand, rateCommand };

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
var csvArgument = new Argument<string>("csv") { Description = "Collection export (Archidekt, Moxfield, ManaBox, simple CSV, text list or the app's MTG Arena JSON)" };
var formatOption = new Option<string?>("--format") { Description = "Legality filter: standard, historic, timeless, pioneer, modern, legacy, vintage, pauper" };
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
    foreach (var m in r.ByMethod.OrderBy(kv => kv.Key)) Console.WriteLine($"  {m.Key}: {m.Value}");
    foreach (var fz in r.Fuzzy) Console.WriteLine($"  fuzzy line {fz.Line}: '{fz.RawName}' -> {fz.Card.Name} (d={fz.Distance})");
    foreach (var u in r.Unmatched) Console.WriteLine($"  unmatched line {u.Line}: '{u.Name}' x{u.Quantity}" + (u.Suggestion is null ? "" : $" (did you mean {u.Suggestion}?)"));

    var engine = new DeckEngine(index);
    var result = engine.AnalyzeAll(collection, format, parseResult.GetValue(topOption));
    Console.WriteLine();
    Console.WriteLine(MarkdownReportRenderer.RenderRanking(result.Ranked, index, lang, result.Synergy));
    if (result.Merged.Count > 0) Console.WriteLine($"dropped, second color barely used: {string.Join(", ", result.Merged)}");
    if (result.Duplicates.Count > 0) Console.WriteLine($"dropped, same cards as a stronger deck: {string.Join(", ", result.Duplicates.Select(d => d.Key + " (" + d.Value + ")"))}");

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
        Console.WriteLine($"{deck.Id}: synergy {deck.Synergy:0.0} ({deck.LinksPerCard:0.0} links per card), feasibility {f.Score:0.0}, coherence {deck.Coherence.Total:0.0}, {deck.TotalCards} cards, {deck.Warnings.Count} warnings -> {outDir}");
    }
    return 0;
});

// improve <csv> --deck <unit id>
var improveCsvArgument = new Argument<string>("csv") { Description = "Collection export, as for suggest" };
var deckOption = new Option<string>("--deck") { Description = "Deck (unit) id, e.g. typal-cat-WG", Required = true };
var budgetOption = new Option<string>("--budget") { Description = "Wildcards to spend: common,uncommon,rare,mythic", DefaultValueFactory = _ => "0,0,0,0" };
var changesOption = new Option<int>("--changes") { Description = "Most card copies to change", DefaultValueFactory = _ => 8 };
var improveCommand = new Command("improve", "Suggest additions to a deck, owned cards and crafted ones") { improveCsvArgument, deckOption, budgetOption, changesOption, dataOption, formatOption, providerOption };
improveCommand.SetAction(async (parseResult, ct) =>
{
    var dataDir = parseResult.GetValue(dataOption)!;
    Format? format = Formats.TryParse(parseResult.GetValue(formatOption), out var f) ? f : null;
    var budget = parseResult.GetValue(budgetOption)!.Split(',').Select(x => int.TryParse(x, out var n) ? n : 0).Concat([0, 0, 0, 0]).Take(4).ToArray();

    var index = await IndexFiles.LoadAsync(dataDir, ct);
    var manifest = await IndexFiles.ReadManifestAsync(dataDir, ct);
    var parsed = ProviderDetector.Parse(await File.ReadAllTextAsync(parseResult.GetValue(improveCsvArgument)!, ct), parseResult.GetValue(providerOption));
    var lookup = new FilePrintingLookup(dataDir, manifest);
    lookup.Preload(parsed.Rows.Where(r => r.SetCode is not null).Select(r => r.SetCode!));
    var collection = new CollectionMatcher(index, lookup, await IndexFiles.LoadArenaIdsAsync(dataDir, manifest, ct)).Match(parsed.Rows);

    var engine = new DeckEngine(index);
    var unit = engine.Units.FirstOrDefault(u => u.Id == parseResult.GetValue(deckOption));
    if (unit is null)
    {
        Console.Error.WriteLine($"unknown deck '{parseResult.GetValue(deckOption)}'");
        return 2;
    }
    var feasibility = engine.Score(unit, collection, format);
    if (!feasibility.PassesGate)
    {
        Console.Error.WriteLine($"{unit.Id} cannot be built from this collection");
        return 2;
    }
    var deck = engine.Build(feasibility, format);
    var texts = await IndexFiles.LoadTextsAsync(dataDir, manifest, ct);
    var options = new DeckBuilder.Core.Improve.ImproveOptions
    {
        Budget = new DeckBuilder.Core.Improve.WildcardBudget(budget[0], budget[1], budget[2], budget[3]),
        MaxChanges = parseResult.GetValue(changesOption),
        Text = texts.Count > 0 ? card => texts.Get(card.Id) : null,
    };
    var improver = new DeckBuilder.Core.Improve.DeckImprover(index, index.Meta.Settings);
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var improvement = improver.Suggest(deck, collection, format, options);
    Console.WriteLine($"{unit.Id}: synergy {deck.Synergy:0.0} ({deck.LinksPerCard:0.0} links per card); {improvement.Menu.Count} additions in {watch.ElapsedMilliseconds} ms");
    foreach (var a in improvement.Menu)
    {
        var cost = a.Craft == 0 ? "owned" : $"craft {a.Craft} {a.CraftRarity.ToString().ToLowerInvariant()}";
        var effect = a.Kind == DeckBuilder.Core.Improve.SwapKind.Mana
            ? $"+{a.SourceGain} sources{(a.Tapped ? ", tapped" : "")}"
            : $"synergy {a.SynergyGain:+0.0;-0.0} · {a.Links} links · {Texts.Links(a.LinkThemes, index, Language.En)}";
        Console.WriteLine($"{(improvement.Plan.Any(p => p.Id == a.Id) ? "*" : " ")} {a.Id,-3} +{a.Copies} {a.Card.Name} · {cost} · {effect} · cuts {string.Join(", ", a.Cuts.Select(c => $"{c.Copies} {c.Card.Name}"))}");
    }
    var planned = improvement.Plan.Select(a => (a.Card, a.Copies)).ToList();
    var resolution = improver.Resolve(deck, collection, format, planned, []);
    var after = engine.Evaluate(unit, resolution.List, collection, format);
    Console.WriteLine($"plan: {string.Join(", ", improvement.Plan.Select(a => $"+{a.Copies} {a.Card.Name}"))} -> synergy {after.Synergy:0.0} ({after.LinksPerCard:0.0} links per card), {after.TotalCards} cards; cuts {string.Join(", ", resolution.Cuts.Select(c => $"{c.Copies} {c.Card.Name}"))}");
    return 0;
});

var root = new RootCommand("DeckBuilder: what can you build from the cards you own?") { dataCommand, cardCommand, suggestCommand, improveCommand };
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
