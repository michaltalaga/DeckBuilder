using System.Diagnostics;
using System.Text.Json;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Llm;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Design;

/// <summary>A built deck: all 60 cards, the plan Claude wrote for it, the copies to craft, and what the checks still find.</summary>
public sealed class DesignedDeck
{
    public required DeckPlan Plan { get; init; }
    public required Color Colors { get; init; }
    /// <summary>Nonland cards, then nonbasic lands, then basics.</summary>
    public required IReadOnlyList<(Card Card, int Copies)> Cards { get; init; }
    public required DeckStats Stats { get; init; }
    /// <summary>What is still wrong with the deck (shown with it).</summary>
    public required IReadOnlyList<DeckCheck> Checks { get; init; }
    /// <summary>What the checks found in Claude's first deck; when any, Claude revised it once.</summary>
    public required IReadOnlyList<DeckCheck> FirstChecks { get; init; }
    /// <summary>What the app changed in Claude's answer to keep to the rules, in English.</summary>
    public required IReadOnlyList<string> Fixes { get; init; }
    /// <summary>The crafting changes made to the deck built from owned cards, when wildcards were given.</summary>
    public required IReadOnlyList<DeckChange> Crafted { get; init; }
    /// <summary>Card names Claude gave for crafting that the card data ruled out, with why.</summary>
    public IReadOnlyList<string> Dropped { get; init; } = [];
    public required int Calls { get; init; }
}

/// <summary>
/// One change to a deck: <see cref="Copies"/> copies of <see cref="Card"/> brought in, <see cref="Craft"/> of them crafted with
/// <see cref="CraftRarity"/> wildcards, in place of <see cref="Out"/> (nothing while the deck has free slots).
/// </summary>
public sealed record DeckChange(Card Card, int Copies, int Craft, Rarity CraftRarity, IReadOnlyList<(Card Card, int Copies)> Out, IReadOnlyList<string> Roles, string Why);

/// <summary>Suggested changes to a deck, every one checked against the rules, and the deck's plan as it will be after them.</summary>
public sealed class DeckChanges
{
    public required DeckPlan Plan { get; init; }
    public required Color Colors { get; init; }
    public required IReadOnlyList<DeckChange> Changes { get; init; }
    /// <summary>Slots the deck had free before the changes.</summary>
    public required int Free { get; init; }
    /// <summary>Changes and card names that could not be made, with why, in English.</summary>
    public required IReadOnlyList<string> Dropped { get; init; }
    public required int Calls { get; init; }
}

/// <summary>
/// An earlier round of suggestions for a deck that the player commented on: its changes, each with whether the player made it and their
/// comment on it, and their <see cref="Comment"/> on the round as a whole (empty: none). Claude revises the last round with the comments.
/// </summary>
public sealed record SuggestRound(IReadOnlyList<ProposedChange> Changes, string Comment);

/// <summary>
/// Builds and changes decks with Claude from the player's own cards. Claude reads the full rules text of every card in reach and
/// designs the deck (a plan, an engine of enablers and payoffs, every spell with its role); the app checks the rules (copies owned or
/// crafted within the wildcards, 60 cards, legality, colors), builds the mana base, checks the curve, the sources and the roles, and
/// asks Claude once to revise a deck the checks find problems in. Crafting is a second pass: Claude swaps in cards the player could
/// craft, every one checked against the card data and the wildcards. Ask is a conversation about a deck, whose changes are checked the
/// same way and made only by the player.
/// </summary>
public sealed class DeckDesigner
{
    /// <summary>Craftable cards that fit one question (about 100k tokens of rules text); more, and Claude names the ones it wants first.</summary>
    public const int MaxCraftTokens = 100_000;

    private readonly CardIndex _index;
    private readonly CardTexts _texts;
    private readonly ILanguageModel _model;
    private readonly Action<string>? _progress;
    private readonly DeckLists _lists;
    private int _calls;

    public DeckDesigner(CardIndex index, CardTexts texts, ILanguageModel model, Action<string>? progress = null)
    {
        _index = index;
        _texts = texts;
        _model = model;
        _progress = progress;
        _lists = new DeckLists(index, texts);
    }

    /// <summary>The deck lists of this index: mana bases, numbers, checks.</summary>
    public DeckLists Lists => _lists;

    // Build ------------------------------------------------------------------------------------------------------------------------

    public async Task<DesignedDeck> BuildAsync(DeckRequest request, Collection collection, CancellationToken ct)
    {
        _calls = 0;
        var pool = CardPool.Build(_index, collection, request.Format, request.Colors);
        if (!pool.Cards.Any(c => !c.Card.IsLand)) throw new DesignException("None of the player's cards fit this format and these colors.");
        var owned = Owned(collection);
        var system = DesignPrompts.BuildSystem(request.Language);
        var schema = DesignPrompts.BuildSchema(pool.Ids);
        var input = DesignPrompts.BuildInput(request, pool, _texts);
        Report($"Claude designs the deck from {pool.Cards.Count} cards (about {input.Length / 4000}k tokens)");
        var answer = DesignPrompts.ReadDesign(await AskAsync(system, schema, input, ct), pool);
        if (answer.Cards.Count == 0) throw new DesignException("Claude's answer named no cards.");

        var draft = Assemble(answer, pool, request, owned, enforce: false);
        var first = draft.Checks;
        if (first.Count > 0 || answer.Unknown.Count > 0)
        {
            Report("The checks found: " + string.Join(" ", first.Select(c => DeckChecks.Describe(c, Language.En))) + " Claude revises the deck");
            var revision = DesignPrompts.RevisionInput(input, answer, draft.Cards, draft.Colors, draft.Stats, first);
            var revised = DesignPrompts.ReadDesign(await AskAsync(system, schema, revision, ct), pool);
            if (revised.Cards.Count > 0) answer = revised;
        }
        var deck = Assemble(answer, pool, request, owned, enforce: true);
        var plan = PlanOf(answer, deck.Cards);
        if (request.Budget.Total == 0)
            return Done(deck, plan, first, request, owned, [], []);

        // Crafting: the deck from owned cards, with swaps for cards the player could craft.
        var changes = await ChangesAsync(request, new DeckSoFar { Cards = deck.Cards, Plan = plan, Colors = deck.Colors, MaxCopies = 60 }, collection, crafting: true, [], ct);
        var list = DeckLists.Apply(deck.Cards, changes.Changes);
        var crafted = deck with { Cards = list };
        return Done(crafted, changes.Plan.WithNotes([], list.Select(x => x.Card.Name).ToHashSet()), first, request, owned, changes.Changes, changes.Dropped);
    }

    private DesignedDeck Done(Draft deck, DeckPlan plan, IReadOnlyList<DeckCheck> first, DeckRequest request, IReadOnlyDictionary<int, int> owned,
        IReadOnlyList<DeckChange> crafted, IReadOnlyList<string> dropped)
    {
        // The rules hold for every deck the app builds, whatever Claude answered: a breach here is a bug in the steps above.
        var craftedCopies = new Dictionary<int, int>();
        foreach (var c in crafted) craftedCopies[c.Card.Id] = craftedCopies.GetValueOrDefault(c.Card.Id) + c.Craft;
        DeckValidator.Validate(deck.Cards, deck.Colors, request.Format, card => owned.GetValueOrDefault(card.Id) + craftedCopies.GetValueOrDefault(card.Id));
        var roles = RolesOf(plan);
        var stats = DeckChecks.Stats(deck.Cards, roles, _lists.Produces);
        var checks = DeckChecks.Run(deck.Cards, deck.Colors, request.Format, c => owned.GetValueOrDefault(c.Id), request.Budget, roles, plan.Pace, _index.HasArena, EntersTapped, _lists.Produces);
        return new DesignedDeck
        {
            Plan = plan with { Lands = stats.Lands },
            Colors = deck.Colors,
            Cards = deck.Cards,
            Stats = stats,
            Checks = checks,
            FirstChecks = first,
            Fixes = deck.Fixes,
            Crafted = crafted,
            Dropped = dropped,
            Calls = _calls,
        };
    }

    /// <summary>A deck list from Claude's answer and its checks.</summary>
    private sealed record Draft(IReadOnlyList<(Card Card, int Copies)> Cards, Color Colors, DeckStats Stats, IReadOnlyList<DeckCheck> Checks, IReadOnlyList<string> Fixes);

    /// <summary>
    /// The 60 cards of an answer: its nonland cards and the lands Claude picked, then the mana base the app builds for the rest of the
    /// lands. With <paramref name="enforce"/>, the rules hold whatever Claude answered: copies cut to the ones owned and allowed, cards
    /// out of the colors or the format left out, the lands within reason, and the count made 60 (copies cut, or lands added).
    /// </summary>
    private Draft Assemble(DesignAnswer answer, CardPool pool, DeckRequest request, IReadOnlyDictionary<int, int> owned, bool enforce)
    {
        var fixes = new List<string>();
        var allowed = request.Colors ?? (answer.Colors != Color.None ? answer.Colors : answer.Cards.Aggregate(Color.None, (c, x) => c | x.Card.Identity));
        var cards = new List<(DesignedCard Card, int Copies)>();
        foreach (var c in answer.Cards)
        {
            var copies = c.Copies;
            if (enforce)
            {
                if (!Colors.IsSubsetOf(c.Card.Identity, allowed))
                {
                    fixes.Add($"{c.Card.Name} left out: outside the deck's colors {Colors.ToCode(allowed)}.");
                    continue;
                }
                var most = Math.Min(c.Pool.Limit, c.Pool.Owned);
                if (copies > most)
                {
                    fixes.Add($"{c.Card.Name}: {copies} copies cut to {most} ({(most < c.Pool.Limit ? "owned" : "the most allowed")}).");
                    copies = most;
                }
                if (copies <= 0) continue;
            }
            cards.Add((c, copies));
        }
        if (enforce && answer.Unknown.Count > 0) fixes.Add($"Left out ids that name no card: {string.Join(", ", answer.Unknown)}.");

        var spellCopies = cards.Where(x => !x.Card.Card.IsLand).Sum(x => x.Copies);
        var average = spellCopies == 0 ? 0 : cards.Where(x => !x.Card.Card.IsLand).Sum(x => x.Copies * DeckChecks.CurveMv(x.Card.Card)) / (double)spellCopies;
        var lands = answer.Lands;
        if (lands <= 0 || (enforce && (lands < 16 || lands > 28)))
        {
            var wanted = DeckChecks.LandsFor(average);
            if (enforce && lands > 0) fixes.Add($"{lands} lands changed to {wanted}, as the curve wants.");
            lands = wanted;
        }
        if (enforce)
        {
            // Too many cards: the copies that matter least go, one at a time (cards outside the engine, the most copies first, the last listed).
            while (cards.Sum(x => x.Copies) - cards.Where(x => x.Card.Card.IsLand).Sum(x => x.Copies) > DeckChecks.DeckSize - lands)
            {
                var at = Weakest(cards);
                fixes.Add($"One copy of {cards[at].Card.Card.Name} cut: the deck had more than {DeckChecks.DeckSize - lands} nonland cards.");
                cards[at] = (cards[at].Card, cards[at].Copies - 1);
                if (cards[at].Copies == 0) cards.RemoveAt(at);
            }
            var short_ = DeckChecks.DeckSize - lands - cards.Where(x => !x.Card.Card.IsLand).Sum(x => x.Copies);
            if (short_ > 0)
            {
                fixes.Add($"{short_} more lands: the nonland cards fell {short_} short of {DeckChecks.DeckSize - lands}.");
                lands += short_;
            }
        }

        var spells = cards.Where(x => !x.Card.Card.IsLand).Select(x => (x.Card.Card, x.Copies)).ToList();
        var picked = cards.Where(x => x.Card.Card.IsLand).Select(x => (x.Card.Card, x.Copies)).ToList();
        // The deck's colors are the allowed ones its cards use: Esper asked for and no black card played makes no Swamps.
        var used = spells.Concat(picked).Aggregate(Color.None, (c, x) => c | x.Card.Identity);
        var colors = (allowed & used) != Color.None ? allowed & used : allowed;
        var ownedLands = pool.Cards.Where(c => c.Card.IsLand && picked.All(p => p.Card.Id != c.Card.Id)).Select(c => (c.Card, Math.Min(c.Owned, c.Limit)));
        var mana = ManaBaseBuilder.Build(colors, spells, ownedLands, Math.Max(0, lands - picked.Sum(x => x.Copies)), EntersTapped, picked, _lists.Produces,
            DeckLists.ManaFor(answer.Pace));
        var list = spells.Concat(picked).Concat(mana.Nonbasics).Concat(Basics(mana)).ToList();

        var roles = new Dictionary<int, IReadOnlyList<string>>();
        foreach (var c in answer.Cards) roles[c.Card.Id] = c.Roles;
        IReadOnlyList<string> RolesOf(Card card) => roles.GetValueOrDefault(card.Id) ?? [];
        var stats = DeckChecks.Stats(list, RolesOf, _lists.Produces);
        var checks = DeckChecks.Run(list, colors, request.Format, c => owned.GetValueOrDefault(c.Id), WildcardBudget.None, RolesOf, answer.Pace, _index.HasArena, EntersTapped, _lists.Produces);
        return new Draft(list, colors, stats, checks, fixes);
    }

    /// <summary>The copy to cut first: a card outside the engine (any when all are in it), the one with the most copies, the last listed.</summary>
    private static int Weakest(List<(DesignedCard Card, int Copies)> cards)
    {
        var best = -1;
        for (var i = 0; i < cards.Count; i++)
        {
            if (cards[i].Card.Card.IsLand) continue;
            if (best < 0) { best = i; continue; }
            var engine = cards[i].Card.Roles.Contains(Roles.Engine);
            var bestEngine = cards[best].Card.Roles.Contains(Roles.Engine);
            if (engine != bestEngine ? !engine : cards[i].Copies >= cards[best].Copies) best = i;
        }
        return best;
    }

    private DeckPlan PlanOf(DesignAnswer answer, IReadOnlyList<(Card Card, int Copies)> list)
    {
        var inDeck = list.Select(x => x.Card.Name).ToHashSet(StringComparer.Ordinal);
        var notes = answer.Cards.Where(c => inDeck.Contains(c.Card.Name)).Select(c => new CardNote(c.Card.Name, c.Roles, c.Why)).ToList();
        var engine = answer.Engine
            .Select(p => p with { Enablers = p.Enablers.Where(inDeck.Contains).ToList(), Payoffs = p.Payoffs.Where(inDeck.Contains).ToList() })
            .Where(p => p.Enablers.Count + p.Payoffs.Count > 0)
            .ToList();
        return new DeckPlan(answer.Name, answer.Pace, answer.Plan, engine, list.Where(x => x.Card.IsLand).Sum(x => x.Copies), notes);
    }

    // Suggest and Improve ------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The next cards for a deck so far, or swaps for a full one (Improve): Claude reads the deck with its plan (writing one for a deck
    /// started by hand) and the player's other cards in its colors; with wildcards, cards to craft too. Every change is checked: pinned
    /// cards stay, copies owned or crafted within the wildcards, at most 4, free slots filled first, a full deck stays at its size.
    /// With earlier <paramref name="rounds"/> of suggestions the player commented on, Claude revises the last one as the comments ask,
    /// for the deck as it is now.
    /// </summary>
    public Task<DeckChanges> SuggestAsync(DeckRequest request, DeckSoFar deck, Collection collection, IReadOnlyList<SuggestRound> rounds, CancellationToken ct)
    {
        _calls = 0;
        return ChangesAsync(request, deck, collection, crafting: request.Budget.Total > 0, rounds, ct);
    }

    private async Task<DeckChanges> ChangesAsync(DeckRequest request, DeckSoFar deck, Collection collection, bool crafting, IReadOnlyList<SuggestRound> rounds,
        CancellationToken ct)
    {
        var colors = ColorsOf(deck, request);
        Color? within = colors == Color.None ? null : colors;
        var dropped = new List<string>();
        var crafts = new List<Card>();
        var owned = Owned(collection);
        if (crafting && within is { } c)
        {
            var candidates = _index.Cards.Where(card => !card.IsBasicLand && !owned.ContainsKey(card.Id) && (card.OnArena || !_index.HasArena)
                && (request.Format is not { } f || card.IsLegal(f)) && Colors.IsSubsetOf(card.Identity, c) && request.Budget.For(WildcardBudget.RarityOf(card)) > 0).ToList();
            if (CardPool.Tokens(candidates, _texts) <= MaxCraftTokens) crafts = candidates;
            else crafts = await NamedCraftsAsync(request with { Colors = c }, deck, collection, dropped, ct);
        }

        var pool = CardPool.Build(_index, collection, request.Format, within, deck.Cards, deck.Pinned, crafts, budget: crafting ? request.Budget : null);
        var (free, plannedLands, hasLands, maxCopies) = Slots(deck);
        var input = DesignPrompts.ChangesInput(request with { Colors = within }, pool, _texts, deck.Plan, free, plannedLands, hasLands, maxCopies, rounds);
        var what = rounds.Count > 0 ? "revises its suggestions with the player's comments" : free > 0 ? "picks the next cards" : "suggests changes";
        Report($"Claude {what} from {pool.Cards.Count} cards (about {input.Length / 4000}k tokens)");
        var answer = DesignPrompts.ReadChanges(await AskAsync(DesignPrompts.ChangesSystem(request.Language, crafting && pool.Cards.Any(x => x.CraftRarity is not null)),
            DesignPrompts.ChangesSchema(pool.Ids), input, ct), pool);

        var changes = Check(answer.Changes, deck, free, maxCopies, crafting ? request.Budget : WildcardBudget.None, dropped);
        var name = answer.Name.Length > 0 ? answer.Name : deck.Plan?.Name ?? "";
        var plan = new DeckPlan(name, answer.Pace, answer.Plan.Length > 0 ? answer.Plan : deck.Plan?.Plan ?? "",
            answer.Engine.Count > 0 ? answer.Engine : deck.Plan?.Engine ?? [], answer.Lands > 0 ? answer.Lands : plannedLands, deck.Plan?.Notes ?? []);
        plan = plan.WithNotes(answer.Notes.Concat(changes.Select(x => new CardNote(x.Card.Name, x.Roles, x.Why))));
        return new DeckChanges { Plan = plan, Colors = colors, Changes = changes, Free = free, Dropped = dropped, Calls = _calls };
    }

    /// <summary>
    /// The changes that can be made, in Claude's order, each against the deck as the ones before it left it: a known card brought in, at
    /// most 4 copies in the deck, the copies owned and not played yet plus the ones the wildcards left can craft; pinned cards and copies
    /// the deck does not have never go out; free slots fill first, and a full deck takes out what it brings in.
    /// </summary>
    private List<DeckChange> Check(IReadOnlyList<ChangeAnswer> answers, DeckSoFar deck, int free, int maxCopies, WildcardBudget budget, List<string> dropped)
    {
        var inDeck = new Dictionary<int, int>();
        foreach (var (card, copies) in deck.Cards) inDeck[card.Id] = inDeck.GetValueOrDefault(card.Id) + copies;
        var pinned = deck.Pinned.ToHashSet(StringComparer.Ordinal);
        var added = 0;
        var result = new List<DeckChange>();
        foreach (var a in answers)
        {
            if (a.In is not { } incoming)
            {
                dropped.Add($"A change brought in {a.InId}, which names no listed card.");
                continue;
            }
            var card = incoming.Card;
            var outs = new List<(Card Card, int Copies)>();
            foreach (var (pc, n) in a.Out)
            {
                if (pc.Card.Id == card.Id) continue;
                if (pinned.Contains(pc.Card.Name))
                {
                    dropped.Add($"{pc.Card.Name} stays: it is pinned.");
                    continue;
                }
                var have = inDeck.GetValueOrDefault(pc.Card.Id) - outs.Where(o => o.Card.Id == pc.Card.Id).Sum(o => o.Copies);
                if (Math.Min(n, have) > 0) outs.Add((pc.Card, Math.Min(n, have)));
            }
            var outCopies = outs.Sum(o => o.Copies);
            var now = inDeck.GetValueOrDefault(card.Id);
            var k = Math.Min(a.Copies, maxCopies - added);
            if (!card.IsBasicLand) k = Math.Min(k, incoming.Limit - now);
            // Copies owned and not in the deck yet come first; the rest is crafted with what the wildcards left.
            var spare = card.IsBasicLand ? k : Math.Max(0, Math.Min(incoming.Owned, incoming.Limit) - now);
            var rarity = WildcardBudget.RarityOf(card);
            var craftable = incoming.CraftRarity is not null ? Math.Max(0, budget.For(rarity)) : 0;
            k = Math.Min(k, spare + craftable);
            // Free slots fill first; a full deck keeps its size.
            k = Math.Min(k, free + outCopies);
            if (k < outCopies) outs = Trim(outs, k);
            if (k <= 0)
            {
                dropped.Add($"{card.Name} cannot come in: {(spare + craftable == 0 ? "no copies owned or wildcards to craft it" : "nothing to take out, or no copies left to add")}.");
                continue;
            }
            outCopies = outs.Sum(o => o.Copies);
            var craft = Math.Max(0, k - spare);
            budget = budget.Spend(rarity, craft);
            inDeck[card.Id] = now + k;
            foreach (var (o, n) in outs) inDeck[o.Id] -= n;
            free = Math.Max(0, free - (k - outCopies));
            added += k;
            result.Add(new DeckChange(card, k, craft, rarity, outs, a.Roles, a.Why));
            if (added >= maxCopies) break;
        }
        return result;
    }

    private static List<(Card Card, int Copies)> Trim(List<(Card Card, int Copies)> outs, int keep)
    {
        var result = new List<(Card Card, int Copies)>();
        foreach (var (card, n) in outs)
        {
            var take = Math.Min(n, keep);
            if (take <= 0) break;
            result.Add((card, take));
            keep -= take;
        }
        return result;
    }

    /// <summary>
    /// Formats with too many craftable cards to list (Historic: about 290k tokens): Claude names the ones it would craft, the card data
    /// checks every name (it exists, is on MTG Arena, legal, in the deck's colors, and the wildcards have its rarity), and the cards that
    /// pass go into the question that decides the changes, with their rules text.
    /// </summary>
    private async Task<List<Card>> NamedCraftsAsync(DeckRequest request, DeckSoFar deck, Collection collection, List<string> dropped, CancellationToken ct)
    {
        var deckPool = CardPool.Build(_index, collection, request.Format, request.Colors, deck.Cards, deck.Pinned, others: false);
        Report("Claude names the cards it would craft");
        var named = DesignPrompts.ReadNamedCrafts(await AskAsync(DesignPrompts.NamedCraftsSystem(request.Language), DesignPrompts.NamedCraftsSchema(),
            DesignPrompts.NamedCraftsInput(request, deckPool, _texts, deck.Plan), ct));
        var cards = new List<Card>();
        foreach (var n in named)
        {
            var (card, why) = NamedCards.Check(_index, n.Name, request.Format, request.Colors ?? Color.None, request.Budget);
            if (card is null) dropped.Add($"{n.Name}: {why}");
            else if (cards.All(c => c.Id != card.Id)) cards.Add(card);
        }
        return cards;
    }

    // Ask --------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Claude's reply to the player's <paramref name="message"/> about a deck, with the conversation so far: Claude reads the deck with
    /// its plan and the player's other cards in its colors, answers in words, and proposes changes when the conversation comes to some.
    /// Every change is checked as Suggest's are (owned copies, at most 4, pinned cards stay, free slots first, a full deck keeps its
    /// size); none is made.
    /// </summary>
    public async Task<ChatReply> ChatAsync(DeckRequest request, DeckSoFar deck, Collection collection, IReadOnlyList<ChatTurn> conversation, string message,
        CancellationToken ct)
    {
        _calls = 0;
        var colors = ColorsOf(deck, request);
        Color? within = colors == Color.None ? null : colors;
        var pool = CardPool.Build(_index, collection, request.Format, within, deck.Cards, deck.Pinned);
        var (free, lands, hasLands, maxCopies) = Slots(deck);
        var input = DesignPrompts.ChatInput(request with { Colors = within }, pool, _texts, deck.Plan, free, lands, hasLands, conversation, message);
        Report($"Claude replies about the deck, with {pool.Cards.Count} cards (about {input.Length / 4000}k tokens)");
        var answer = DesignPrompts.ReadChat(await AskAsync(DesignPrompts.ChatSystem(request.Language), DesignPrompts.ChatSchema(pool.Ids), input, ct), pool);
        if (answer.Text.Length == 0) throw new DesignException("Claude's reply was empty.");
        var dropped = new List<string>();
        var changes = Check(answer.Changes, deck, free, maxCopies, WildcardBudget.None, dropped);
        return new ChatReply { Text = answer.Text, Changes = changes, Free = free, Dropped = dropped, Calls = _calls };
    }

    // Ideas ------------------------------------------------------------------------------------------------------------------------

    /// <summary>What can I build? Six to ten deck ideas from the whole collection (in the format and colors asked, when given).</summary>
    public async Task<IReadOnlyList<DeckIdea>> IdeasAsync(DeckRequest request, Collection collection, CancellationToken ct)
    {
        _calls = 0;
        var pool = CardPool.Build(_index, collection, request.Format, request.Colors, lands: false);
        if (pool.Cards.Count == 0) throw new DesignException("None of the player's cards fit this format and these colors.");
        var input = DesignPrompts.IdeasInput(request, pool, _texts);
        Report($"Claude reads {pool.Cards.Count} cards for deck ideas (about {input.Length / 4000}k tokens)");
        var ideas = DesignPrompts.ReadIdeas(await AskAsync(DesignPrompts.IdeasSystem(request.Language), DesignPrompts.IdeasSchema(pool.Ids), input, ct), pool);
        if (ideas.Count == 0) throw new DesignException("Claude's answer held no deck ideas.");
        return ideas;
    }

    // Shared -----------------------------------------------------------------------------------------------------------------------

    private async Task<JsonElement> AskAsync(string system, string schema, string input, CancellationToken ct)
    {
        _calls++;
        var watch = Stopwatch.StartNew();
        var answer = await _model.AskAsync(system, schema, input, ct);
        Report($"  answered in {watch.Elapsed.TotalSeconds:0} s");
        return answer;
    }

    private void Report(string message) => _progress?.Invoke(message);

    /// <summary>The deck's colors: the ones picked and every color its cards need; the request's when the deck has none.</summary>
    private static Color ColorsOf(DeckSoFar deck, DeckRequest request)
    {
        var colors = deck.Cards.Where(x => !x.Card.IsBasicLand).Aggregate(deck.Colors, (c, x) => c | x.Card.Identity);
        return colors == Color.None ? request.Colors ?? Color.None : colors;
    }

    /// <summary>
    /// The slots a deck has free (while it has no lands, for nonland cards next to the mana base it will get), the lands it plays or will
    /// play, whether it has any, and the most copies changes to it may bring in.
    /// </summary>
    private static (int Free, int Lands, bool HasLands, int MaxCopies) Slots(DeckSoFar deck)
    {
        var spells = deck.Cards.Where(x => !x.Card.IsLand).Sum(x => x.Copies);
        var landCopies = deck.Cards.Where(x => x.Card.IsLand).Sum(x => x.Copies);
        var hasLands = landCopies > 0;
        var lands = hasLands ? landCopies : deck.Plan is { Lands: > 0 } p ? p.Lands : DeckChecks.LandsFor(AverageMv(deck.Cards));
        var free = Math.Max(0, hasLands ? DeckChecks.DeckSize - spells - landCopies : DeckChecks.DeckSize - lands - spells);
        return (free, lands, hasLands, Math.Max(1, free > 0 ? Math.Min(free, deck.MaxCopies) : deck.MaxCopies));
    }

    private bool EntersTapped(Card card) => _lists.EntersTapped(card);

    private static Dictionary<int, int> Owned(Collection collection) => DeckLists.Owned(collection);

    private static Func<Card, IReadOnlyList<string>> RolesOf(DeckPlan plan) => DeckLists.RolesOf(plan);

    private static double AverageMv(IReadOnlyList<(Card Card, int Copies)> cards) => DeckLists.AverageMv(cards);

    private IEnumerable<(Card Card, int Copies)> Basics(ManaBase mana) => _lists.Basics(mana);
}

/// <summary>Deck lists without Claude: a mana base added to one, its numbers and checks, changes made to it.</summary>
public sealed class DeckLists
{
    private readonly CardIndex _index;
    private readonly CardTexts _texts;

    public DeckLists(CardIndex index, CardTexts texts)
    {
        _index = index;
        _texts = texts;
    }

    /// <summary>
    /// The list with a mana base filling it to <paramref name="lands"/> lands (the curve's count when 0): the player's lands of its colors
    /// that make two or more of them, then basics by colored pips. Lands already in the list, basics too, stay as they are and count
    /// toward the lands and the sources of each color: lands are only added.
    /// </summary>
    /// <param name="pace">The deck's pace, which caps the lands entering tapped (see <see cref="DeckChecks.Needs"/>).</param>
    public List<(Card Card, int Copies)> WithManaBase(IReadOnlyList<(Card Card, int Copies)> list, Color colors, Collection collection, Format? format, int lands = 0,
        string? pace = null)
    {
        var spells = list.Where(x => !x.Card.IsLand).ToList();
        if (lands <= 0) lands = DeckChecks.LandsFor(AverageMv(list));
        var open = lands - list.Where(x => x.Card.IsLand).Sum(x => x.Copies);
        if (open <= 0) return list.ToList();
        var inList = list.Select(x => x.Card.Id).ToHashSet();
        var owned = collection.Cards
            .Where(o => o.Card.IsLand && !inList.Contains(o.Card.Id) && (format is not { } f || o.Card.IsLegal(f)) && (!CardPool.ArenaOnly(_index, format) || o.Card.OnArena))
            .Select(o => (o.Card, Math.Min(4, o.Quantity)));
        var mana = ManaBaseBuilder.Build(colors, spells, owned, open, EntersTapped, list.Where(x => x.Card.IsLand).ToList(), Produces, ManaFor(pace));
        var result = list.ToList();
        foreach (var (card, n) in mana.Nonbasics.Concat(Basics(mana)))
        {
            var at = result.FindIndex(x => x.Card.Id == card.Id);
            if (at >= 0) result[at] = (card, result[at].Copies + n);
            else result.Add((card, n));
        }
        return result;
    }

    /// <summary>The numbers of a list and what the checks find in it, with the roles from <paramref name="plan"/>.</summary>
    public (DeckStats Stats, List<DeckCheck> Checks) Evaluate(IReadOnlyList<(Card Card, int Copies)> list, Color colors, Format? format, Collection collection,
        WildcardBudget budget, DeckPlan? plan)
    {
        var owned = Owned(collection);
        var roles = plan is null ? (Func<Card, IReadOnlyList<string>>)(_ => []) : RolesOf(plan);
        return (DeckChecks.Stats(list, roles, Produces), DeckChecks.Run(list, colors, format, c => owned.GetValueOrDefault(c.Id), budget, roles, plan?.Pace, _index.HasArena, EntersTapped, Produces));
    }

    /// <summary>The list with the changes made: the copies they take out gone, the cards they bring in added after the last card of their kind.</summary>
    public static List<(Card Card, int Copies)> Apply(IReadOnlyList<(Card Card, int Copies)> list, IEnumerable<DeckChange> changes)
    {
        var result = list.Select(x => (x.Card, x.Copies)).ToList();
        foreach (var change in changes)
        {
            foreach (var (card, n) in change.Out)
            {
                var at = result.FindIndex(x => x.Card.Id == card.Id);
                if (at < 0) continue;
                result[at] = (card, result[at].Copies - n);
            }
            var i = result.FindIndex(x => x.Card.Id == change.Card.Id);
            if (i >= 0) result[i] = (change.Card, result[i].Copies + change.Copies);
            else
            {
                // A new card goes after the last card of its kind: spells before lands, basics last.
                var after = change.Card.IsLand ? result.FindLastIndex(x => x.Card.IsLand && !x.Card.IsBasicLand) : result.FindLastIndex(x => !x.Card.IsLand);
                if (after < 0 && change.Card.IsLand) after = result.FindLastIndex(x => !x.Card.IsLand);
                result.Insert(after + 1, (change.Card, change.Copies));
            }
        }
        return result.Where(x => x.Copies > 0).ToList();
    }

    public bool EntersTapped(Card card) => ManaText.EntersTapped(_texts.Get(card.Id));

    /// <summary>The colors a land gives a deck: the mana it makes and the basic lands it fetches.</summary>
    public Color Produces(Card card) => card.IsLand ? card.Produced | ManaText.Fetches(_texts.Get(card.Id)) : card.Produced;

    public IEnumerable<(Card Card, int Copies)> Basics(ManaBase mana)
    {
        foreach (var color in Colors.Wubrg.Append(Color.None))
            if (mana.Basics.GetValueOrDefault(color) is > 0 and var n && _index.Basics.TryGetValue(color, out var basic)) yield return (basic, n);
    }

    public static Dictionary<int, int> Owned(Collection collection)
    {
        var owned = new Dictionary<int, int>(collection.Cards.Count);
        foreach (var o in collection.Cards) owned[o.Card.Id] = o.Quantity;
        return owned;
    }

    public static Func<Card, IReadOnlyList<string>> RolesOf(DeckPlan plan) => card => plan.NoteOf(card.Name)?.Roles ?? [];

    /// <summary>How a mana base is picked for a deck of this pace: no more lands entering tapped than the checks allow it.</summary>
    public static ManaSettings ManaFor(string? pace)
        => pace is null ? ManaSettings.Default : ManaSettings.Default with { MaxTappedLands = Math.Min(ManaSettings.Default.MaxTappedLands, DeckChecks.Needs(pace).Tapped) };

    public static double AverageMv(IReadOnlyList<(Card Card, int Copies)> cards)
    {
        var spells = cards.Where(x => !x.Card.IsLand).ToList();
        var copies = spells.Sum(x => x.Copies);
        return copies == 0 ? 0 : spells.Sum(x => x.Copies * DeckChecks.CurveMv(x.Card)) / (double)copies;
    }
}
