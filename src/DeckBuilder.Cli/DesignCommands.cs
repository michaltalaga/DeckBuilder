using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using DeckBuilder.ArenaReader;
using DeckBuilder.Core.Arena;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Design;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Build;
using DeckBuilder.Core.Llm;

/// <summary>
/// <c>build</c> and <c>ideas</c>: Claude designs decks from the player's own cards (<see cref="DeckDesigner"/>), read from MTG Arena
/// running on this PC or from a collection file.
/// </summary>
internal static class DesignCommands
{
    private static readonly JsonSerializerOptions FileJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static Command Build(Option<string> dataOption, Option<string> langOption)
    {
        var requestArgument = new Argument<string>("request") { Description = "The deck in your own words: \"UB control\", \"aggro\", \"built around Sheoldred\"; empty lets Claude choose", Arity = ArgumentArity.ZeroOrOne, DefaultValueFactory = _ => "" };
        var deckOption = new Option<string?>("--deck") { Description = "The deck so far: a deck list (MTG Arena's Export) or a file written by --out. Claude suggests the next cards, or swaps when it is full" };
        var pinOption = new Option<string[]>("--pin") { Description = "A card of --deck that must stay (repeat for more)", DefaultValueFactory = _ => [] };
        var countOption = new Option<int>("--count") { Description = "Most card copies a suggestion brings in", DefaultValueFactory = _ => 60 };
        var outOption = new Option<string?>("--out") { Description = "Write the deck and its plan to this JSON file (for a later --deck)" };
        var options = new Shared();
        var command = new Command("build", "Build a deck with Claude from your own cards, or suggest the next cards for one (--deck)")
        {
            requestArgument, deckOption, pinOption, countOption, outOption, dataOption, langOption,
            options.Format, options.Colors, options.Budget, options.Collection, options.Provider, options.Model, options.Effort, options.Claude, options.Trace,
        };
        command.SetAction(async (parseResult, ct) =>
        {
            var setup = await options.LoadAsync(parseResult, parseResult.GetValue(dataOption)!, parseResult.GetValue(langOption), ct);
            if (setup is null) return 2;
            var (index, collection, designer, request, manifest) = setup.Value;
            request = request with { Text = parseResult.GetValue(requestArgument) ?? "" };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (parseResult.GetValue(deckOption) is not { } deckPath)
                {
                    var deck = await designer.BuildAsync(request, collection, ct);
                    PrintDeck(deck.Plan, deck.Colors, deck.Cards, deck.Stats, deck.Checks, collection);
                    if (deck.FirstChecks.Count > 0)
                        Console.WriteLine("Claude revised its first deck, which the checks found: " + string.Join(" ", deck.FirstChecks.Select(c => DeckChecks.Describe(c, Language.En))));
                    foreach (var fix in deck.Fixes) Console.WriteLine("App fix: " + fix);
                    if (deck.Crafted.Count > 0)
                    {
                        Console.WriteLine("Crafting changes:");
                        foreach (var change in deck.Crafted) PrintChange(change);
                    }
                    foreach (var d in deck.Dropped) Console.WriteLine("Not taken: " + d);
                    Console.WriteLine($"{deck.Calls} Claude calls, {watch.Elapsed.TotalSeconds:0} s");
                    if (parseResult.GetValue(outOption) is { } path) await SaveAsync(path, deck.Plan, deck.Colors, request.Format, deck.Cards, [], ct);
                    return 0;
                }

                var (soFar, format) = await LoadDeckAsync(deckPath, index, manifest, collection, ct);
                if (soFar is null) return 2;
                soFar = soFar with { Pinned = [.. soFar.Pinned, .. parseResult.GetValue(pinOption) ?? []], MaxCopies = parseResult.GetValue(countOption) };
                request = request with { Format = request.Format ?? format };
                var changes = await designer.SuggestAsync(request, soFar, collection, [], ct);
                Console.WriteLine();
                Console.WriteLine($"== {changes.Plan.Name} ({Colors.ToCode(changes.Colors)}) · {changes.Plan.Pace} · {(changes.Free > 0 ? $"{changes.Free} free slots" : "full")} ==");
                Console.WriteLine("Plan: " + changes.Plan.Plan);
                foreach (var p in changes.Plan.Engine) Console.WriteLine($"Engine, {p.Name}: {string.Join(", ", p.Enablers)} -> {string.Join(", ", p.Payoffs)}. {p.How}");
                Console.WriteLine($"Changes ({changes.Changes.Sum(c => c.Copies)} copies):");
                foreach (var change in changes.Changes) PrintChange(change);
                foreach (var d in changes.Dropped) Console.WriteLine("Not taken: " + d);

                // The deck after every change, with a mana base when it has no lands yet, as the checks see it.
                var after = DeckLists.Apply(soFar.Cards, changes.Changes);
                if (!after.Any(x => x.Card.IsLand)) after = designer.Lists.WithManaBase(after, changes.Colors, collection, request.Format, changes.Plan.Lands, changes.Plan.Pace);
                var (stats, checks) = designer.Lists.Evaluate(after, changes.Colors, request.Format, collection, request.Budget, changes.Plan);
                Console.WriteLine();
                Console.WriteLine("The deck after every change" + (soFar.Cards.Any(x => x.Card.IsLand) ? ":" : ", with the mana base the app adds:"));
                PrintDeck(changes.Plan, changes.Colors, after, stats, checks, collection);
                Console.WriteLine($"{changes.Calls} Claude calls, {watch.Elapsed.TotalSeconds:0} s");
                if (parseResult.GetValue(outOption) is { } outPath) await SaveAsync(outPath, changes.Plan, changes.Colors, request.Format, after, soFar.Pinned, ct);
                return 0;
            }
            catch (Exception e) when (e is DesignException or LanguageModelException)
            {
                Console.Error.WriteLine(e.Message);
                return 1;
            }
        });
        return command;
    }

    public static Command Ideas(Option<string> dataOption, Option<string> langOption)
    {
        var options = new Shared();
        var command = new Command("ideas", "What can I build? Six to ten deck ideas from your whole collection, by Claude")
        {
            dataOption, langOption, options.Format, options.Colors, options.Collection, options.Provider, options.Model, options.Effort, options.Claude, options.Trace,
        };
        command.SetAction(async (parseResult, ct) =>
        {
            var setup = await options.LoadAsync(parseResult, parseResult.GetValue(dataOption)!, parseResult.GetValue(langOption), ct);
            if (setup is null) return 2;
            var (_, collection, designer, request, _) = setup.Value;
            try
            {
                var ideas = await designer.IdeasAsync(request, collection, ct);
                Console.WriteLine();
                foreach (var idea in ideas)
                {
                    Console.WriteLine($"== {idea.Name} ({Colors.ToCode(idea.Colors)}) · {idea.Pace}");
                    Console.WriteLine("   " + idea.Pitch);
                    Console.WriteLine("   Key cards: " + string.Join(", ", idea.KeyCards));
                    Console.WriteLine($"   build \"{idea.Request}\" --colors {Colors.ToCode(idea.Colors)}");
                }
                return 0;
            }
            catch (Exception e) when (e is DesignException or LanguageModelException)
            {
                Console.Error.WriteLine(e.Message);
                return 1;
            }
        });
        return command;
    }

    /// <summary>The options both commands take, and loading what they need: the index, the collection, the language model.</summary>
    private sealed class Shared
    {
        private static readonly LanguageModelOptions Defaults = new();

        public Option<string?> Format { get; } = new("--format") { Description = "standard, historic, timeless, pioneer, modern, legacy, vintage or pauper; none: any card" };
        public Option<string?> Colors { get; } = new("--colors") { Description = "The deck's colors as WUBRG letters, e.g. UB; none: Claude chooses" };
        public Option<string> Budget { get; } = new("--budget") { Description = "Wildcards to craft with: common,uncommon,rare,mythic", DefaultValueFactory = _ => "0,0,0,0" };
        public Option<string?> Collection { get; } = new("--collection") { Description = "Collection file (any supported export, or Arena card id -> copies JSON); none: read MTG Arena running on this PC" };
        public Option<string> Provider { get; } = new("--provider") { Description = $"The language model: {ClaudeCodeModel.Provider} (the claude CLI, signed in) or {AnthropicApiModel.Provider} (the Anthropic API, key in ANTHROPIC_API_KEY)", DefaultValueFactory = _ => Defaults.Provider };
        public Option<string?> Model { get; } = new("--model") { Description = $"The provider's model; none: {ClaudeCodeModel.DefaultModel} ({ClaudeCodeModel.Provider}), {AnthropicApiModel.DefaultModel} ({AnthropicApiModel.Provider})" };
        public Option<string> Effort { get; } = new("--effort") { Description = "low, medium, high, xhigh or max", DefaultValueFactory = _ => Defaults.Effort };
        public Option<string> Claude { get; } = new("--claude") { Description = "Path of the claude executable", DefaultValueFactory = _ => Defaults.Command };
        public Option<string?> Trace { get; } = new("--trace") { Description = "Folder to write every question to the model and its answer to" };

        public async Task<(CardIndex Index, Collection Collection, DeckDesigner Designer, DeckRequest Request, IndexManifest Manifest)?> LoadAsync(
            ParseResult parseResult, string dataDir, string? lang, CancellationToken ct)
        {
            Format? format = null;
            if (parseResult.GetValue(Format) is { Length: > 0 } formatKey)
            {
                if (!Formats.TryParse(formatKey, out var f))
                {
                    Console.Error.WriteLine($"unknown format '{formatKey}'");
                    return null;
                }
                format = f;
            }
            Color? colors = parseResult.GetValue(Colors) is { Length: > 0 } code ? DeckBuilder.Core.Model.Colors.Parse(code) : null;
            var model = LanguageModels.Create(new LanguageModelOptions
            {
                Provider = parseResult.GetValue(Provider)!,
                Model = parseResult.GetValue(Model) ?? "",
                Effort = parseResult.GetValue(Effort)!,
                Command = parseResult.GetValue(Claude)!,
            });
            if (model.Unavailable is { } unavailable)
            {
                Console.Error.WriteLine(unavailable);
                return null;
            }
            if (parseResult.GetValue(Trace) is { } trace) model = new TracedModel(model, Directory.CreateDirectory(trace).FullName);
            var index = await IndexFiles.LoadAsync(dataDir, ct);
            var manifest = await IndexFiles.ReadManifestAsync(dataDir, ct);
            var texts = await IndexFiles.LoadTextsAsync(dataDir, manifest, ct);
            if (texts.Count == 0)
            {
                Console.Error.WriteLine("this index has no rules text (texts.json.gz): run data build again");
                return null;
            }
            var collection = await LoadCollectionAsync(parseResult.GetValue(Collection), index, manifest, await IndexFiles.LoadArenaIdsAsync(dataDir, manifest, ct), ct);
            if (collection is null) return null;

            Console.WriteLine($"model: {model.Name}");
            var designer = new DeckDesigner(index, texts, model, message => Console.WriteLine(message));
            var request = new DeckRequest
            {
                Format = format,
                Colors = colors,
                Budget = WildcardBudget.Parse(parseResult.GetValue(Budget)),
                Language = string.Equals(lang, "pl", StringComparison.OrdinalIgnoreCase) ? Language.Pl : Language.En,
            };
            return (index, collection, designer, request, manifest);
        }
    }

    /// <summary>A model that writes every question and its answer to a folder (<c>--trace</c>).</summary>
    private sealed class TracedModel(ILanguageModel model, string folder) : ILanguageModel
    {
        private int _asked;

        public string Name => model.Name;

        public string? Unavailable => model.Unavailable;

        public async Task<JsonElement> AskAsync(string system, string schema, string input, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref _asked).ToString("00", CultureInfo.InvariantCulture);
            await File.WriteAllTextAsync(Path.Combine(folder, n + "-question.txt"), system + "\n\n=== schema\n" + schema + "\n\n=== input\n" + input, ct);
            var answer = await model.AskAsync(system, schema, input, ct);
            await File.WriteAllTextAsync(Path.Combine(folder, n + "-answer.json"), JsonSerializer.Serialize(answer, FileJson), ct);
            return answer;
        }
    }

    private static async Task<Collection?> LoadCollectionAsync(string? path, CardIndex index, IndexManifest manifest, ArenaIdMap arenaIds, CancellationToken ct)
    {
        ParsedCollection parsed;
        if (path is null)
        {
            var read = ArenaCollectionReader.Read();
            if (read.Status != ArenaReadStatus.Ok)
            {
                Console.Error.WriteLine($"MTG Arena could not be read ({read.Status}{(read.Detail is null ? "" : ": " + read.Detail)}): start it, or pass --collection <file>");
                return null;
            }
            parsed = ArenaCollection.ToParsed(read.Cards, read.Names);
        }
        else
        {
            var text = await File.ReadAllTextAsync(path, ct);
            parsed = ProviderDetector.Parse(text);
            if (parsed.Error is not null && TryReadArenaMap(text, out var cards)) parsed = ArenaCollection.ToParsed(cards);
            if (parsed.Error is not null)
            {
                Console.Error.WriteLine($"could not read the collection: {parsed.Error}");
                return null;
            }
        }
        var collection = new CollectionMatcher(index, manifest.Sets.ToHashSet(), arenaIds).Match(parsed.Rows);
        Console.WriteLine($"collection: {collection.Cards.Count} cards, {collection.TotalCopies} copies ({parsed.ProviderName}); {collection.Report.Unmatched.Count} rows match no card");
        return collection;
    }

    /// <summary>A bare JSON object of Arena card id → copies, as Arena trackers dump the collection.</summary>
    private static bool TryReadArenaMap(string text, out Dictionary<int, int> cards)
    {
        cards = new Dictionary<int, int>();
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (!int.TryParse(p.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt32(out var n)) return false;
                cards[id] = n;
            }
            return cards.Count > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>A deck and its plan as <c>--out</c> writes it, for a later <c>--deck</c>.</summary>
    private sealed record SavedDeck(string Name, string Colors, string? Format, List<SavedCard> Cards, List<string> Pinned, DeckPlan? Plan);

    private sealed record SavedCard(string Name, int Copies);

    private static async Task SaveAsync(string path, DeckPlan plan, Color colors, Format? format, IReadOnlyList<(Card Card, int Copies)> cards, IEnumerable<string> pinned, CancellationToken ct)
    {
        var saved = new SavedDeck(plan.Name, Colors.ToCode(colors), format is { } f ? Formats.Key(f) : null, cards.Select(x => new SavedCard(x.Card.Name, x.Copies)).ToList(), pinned.ToList(), plan);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(saved, FileJson), ct);
        Console.WriteLine($"written to {path}");
    }

    /// <summary>The deck so far: a file <c>--out</c> wrote (cards, pins, plan), or a deck list such as MTG Arena's Export.</summary>
    private static async Task<(DeckSoFar? Deck, Format? Format)> LoadDeckAsync(string path, CardIndex index, IndexManifest manifest, Collection collection, CancellationToken ct)
    {
        var text = await File.ReadAllTextAsync(path, ct);
        if (text.TrimStart().StartsWith('{'))
        {
            var saved = JsonSerializer.Deserialize<SavedDeck>(text, FileJson);
            if (saved is null) return (null, null);
            var list = new List<(Card Card, int Copies)>();
            foreach (var c in saved.Cards)
            {
                if (NamedCards.Find(index, c.Name) is not { } card)
                {
                    Console.Error.WriteLine($"unknown card in {path}: {c.Name}");
                    return (null, null);
                }
                list.Add((card, c.Copies));
            }
            var format = Formats.TryParse(saved.Format, out var f) ? f : (Format?)null;
            return (new DeckSoFar { Cards = list, Pinned = saved.Pinned, Plan = saved.Plan, Colors = Colors.Parse(saved.Colors) }, format);
        }
        var parsed = TextListParser.ReadDeck(text);
        var found = new CollectionMatcher(index, manifest.Sets.ToHashSet()).Match(parsed.Deck);
        foreach (var u in found.Report.Unmatched) Console.Error.WriteLine($"deck line {u.Line} names no card: {u.Name}");
        if (found.Cards.Count == 0) return (null, null);
        var cards = found.Cards.OrderBy(o => o.Printings.Min(p => p.Line)).Select(o => (o.Card, o.Quantity)).ToList();
        return (new DeckSoFar { Cards = cards }, null);
    }

    private static void PrintDeck(DeckPlan plan, Color colors, IReadOnlyList<(Card Card, int Copies)> cards, DeckStats stats, IReadOnlyList<DeckCheck> checks, Collection collection)
    {
        var owned = collection.Cards.ToDictionary(o => o.Card.Id, o => o.Quantity);
        Console.WriteLine();
        Console.WriteLine($"== {plan.Name} ({Colors.ToCode(colors)}) · {plan.Pace} · {stats.Cards} cards, {stats.Lands} lands ==");
        Console.WriteLine("Plan: " + plan.Plan);
        foreach (var p in plan.Engine) Console.WriteLine($"Engine, {p.Name}: {string.Join(", ", p.Enablers)} -> {string.Join(", ", p.Payoffs)}. {p.How}");
        void Section(string title, List<(Card Card, int Copies)> list)
        {
            if (list.Count == 0) return;
            Console.WriteLine($"{title} ({list.Sum(x => x.Copies)}):");
            foreach (var (card, copies) in list)
            {
                var note = plan.NoteOf(card.Name);
                var have = owned.GetValueOrDefault(card.Id);
                var craft = copies > have ? $" [owned {have}, craft {copies - have} {WildcardBudget.RarityOf(card).ToString().ToLowerInvariant()}]" : "";
                Console.WriteLine($"  {copies} {card.Name} {card.ManaCostText}{craft}" + (note is null ? "" : $" · {string.Join(", ", note.Roles)} · {note.Why}"));
            }
        }
        Section("Creatures", cards.Where(x => x.Card.IsCreature && !x.Card.IsLand).ToList());
        Section("Other spells", cards.Where(x => !x.Card.IsCreature && !x.Card.IsLand).ToList());
        var lands = cards.Where(x => x.Card.IsLand).ToList();
        Console.WriteLine($"Lands ({lands.Sum(x => x.Copies)}): " + string.Join(", ", lands.Select(x => $"{x.Copies} {x.Card.Name}" + (x.Card.IsBasicLand || owned.GetValueOrDefault(x.Card.Id) >= x.Copies ? "" : " [not owned]"))));
        Console.WriteLine($"Curve 0/1/2/3/4/5+: {string.Join('/', stats.Curve)} · average mana value {DeckChecks.Number(stats.AverageMv)} · sources "
            + string.Join(", ", Colors.Each(colors).Select(c => $"{Colors.Letter(c)} {stats.Sources[Colors.IndexOf(c)]}"))
            + $" · interaction {stats.Interaction} · early plays {stats.Early}");
        Console.WriteLine(checks.Count == 0 ? "Checks: none" : "Checks:");
        foreach (var check in checks) Console.WriteLine("  - " + DeckChecks.Describe(check, Language.En));
    }

    private static void PrintChange(DeckChange change)
    {
        var craft = change.Craft > 0 ? $" [craft {change.Craft} {change.CraftRarity.ToString().ToLowerInvariant()}]" : "";
        var outs = change.Out.Count == 0 ? "" : " in place of " + string.Join(", ", change.Out.Select(o => $"{o.Copies} {o.Card.Name}"));
        Console.WriteLine($"  + {change.Copies} {change.Card.Name} {change.Card.ManaCostText}{craft}{outs} · {string.Join(", ", change.Roles)} · {change.Why}");
    }
}
