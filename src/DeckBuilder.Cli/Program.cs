using System.CommandLine;
using System.Globalization;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Build;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var dataOption = new Option<string>("--data") { Description = "Built index folder (contains manifest.json)", DefaultValueFactory = _ => "artifacts/data" };
var langOption = new Option<string>("--lang") { Description = "en or pl", DefaultValueFactory = _ => "en" };

// data build
var outOption = new Option<string>("--out") { Description = "Output folder for the index", DefaultValueFactory = _ => "artifacts/data" };
var cacheOption = new Option<string>("--cache") { Description = "Scryfall bulk cache folder", DefaultValueFactory = _ => ".cache/scryfall" };
var forceOption = new Option<bool>("--force") { Description = "Re-download bulk files even when up to date" };
var offlineOption = new Option<bool>("--offline") { Description = "Never touch the network; use cached bulk files" };
var keepOldOption = new Option<bool>("--keep-old") { Description = "Keep previous index versions in the output folder" };
var buildCommand = new Command("build", "Download Scryfall bulk data and build the static card index") { outOption, cacheOption, forceOption, offlineOption, keepOldOption };
buildCommand.SetAction(async (parseResult, ct) =>
{
    var options = new BuildOptions
    {
        OutDir = parseResult.GetValue(outOption)!,
        CacheDir = parseResult.GetValue(cacheOption)!,
        Force = parseResult.GetValue(forceOption),
        Offline = parseResult.GetValue(offlineOption),
        KeepOld = parseResult.GetValue(keepOldOption),
    };
    var report = await new IndexBuilder(options, Console.Out).RunAsync(ct);
    Console.WriteLine();
    Console.WriteLine($"version: {report.Version}");
    Console.WriteLine($"printings: {report.PrintingsSeen} seen; cards: {report.Cards}");
    foreach (var (reason, n) in report.Skipped.OrderByDescending(kv => kv.Value)) Console.WriteLine($"  skipped {reason}: {n}");
    Console.WriteLine($"image urls: {report.ImageUrlMismatches} mismatches of {report.ImageUrlChecked}");
    Console.WriteLine($"arena ids: {report.ArenaIds} mapped ({report.ArenaIdsFromRebalanced} rebalanced A- cards mapped by name)");
    return 0;
});

var dataCommand = new Command("data", "Card index maintenance") { buildCommand };

// card <name>
var nameArgument = new Argument<string>("name") { Description = "Card name" };
var cardCommand = new Command("card", "Show a card's index entry and rules text") { nameArgument, dataOption };
cardCommand.SetAction(async (parseResult, ct) =>
{
    var dataDir = parseResult.GetValue(dataOption)!;
    var index = await IndexFiles.LoadAsync(dataDir, ct);
    var texts = await IndexFiles.LoadTextsAsync(dataDir, await IndexFiles.ReadManifestAsync(dataDir, ct), ct);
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
        var arena = card.ArenaRarity is { } r ? $"on Arena ({r.ToString().ToLowerInvariant()})" : "not on Arena";
        var legal = string.Join(", ", Formats.All.Where(card.IsLegal).Select(Formats.Key));
        Console.WriteLine($"{card.Name} {card.ManaCostText} · {card.TypeLine} · mv {card.EffectiveMv} · {Colors.ToCode(card.Colors)} (identity {Colors.ToCode(card.Identity)}) · {card.Rarity} · {arena} · rank {card.EdhrecRank} · {card.Set.ToUpperInvariant()} {card.CollectorNumber}");
        Console.WriteLine($"  legal in: {(legal.Length > 0 ? legal : "none")}");
        foreach (var line in texts.Get(card.Id).Split('\n')) Console.WriteLine("  " + line);
    }
    return 0;
});

var root = new RootCommand("DeckBuilder: what can you build from the cards you own?")
{
    dataCommand, cardCommand, DesignCommands.Build(dataOption, langOption), DesignCommands.Ideas(dataOption, langOption),
};
return await root.Parse(args).InvokeAsync();
