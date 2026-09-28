using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Workflow;

public sealed class AnalysisResult
{
    /// <summary>Buildable units by deck strength, then the closest misses (one per archetype with no buildable variant).</summary>
    public required IReadOnlyList<FeasibilityResult> Ranked { get; init; }
    /// <summary>Built decks, with explanations, of the first units (the eager limit); the others build on demand.</summary>
    public required IReadOnlyDictionary<string, Deck> Decks { get; init; }
    /// <summary>Every ranked buildable unit's deck, without runner-up explanations, by unit id.</summary>
    public required IReadOnlyDictionary<string, Deck> Built { get; init; }
    /// <summary>Deck synergy (0-100) of every ranked buildable unit, by unit id.</summary>
    public required IReadOnlyDictionary<string, double> Synergy { get; init; }
    /// <summary>Two-color units dropped because their deck barely used one color (the mono-color unit covers them).</summary>
    public required IReadOnlyList<string> Merged { get; init; }
    /// <summary>Units dropped because a stronger deck of another archetype plays mostly the same cards: unit id → that deck's unit id.</summary>
    public required IReadOnlyDictionary<string, string> Duplicates { get; init; }
}

/// <summary>Entry point of the engine: plans units, scores feasibility and builds decks. Hosts drive it unit by unit.</summary>
public sealed class DeckEngine
{
    private readonly FeasibilityScorer _scorer;
    private readonly DeckAssembler _assembler;

    public DeckEngine(CardIndex index)
    {
        Index = index;
        Settings = index.Meta.Settings;
        Units = AnalysisPlanner.PlanUnits(index.Meta.Archetypes);
        _scorer = new FeasibilityScorer(Settings);
        _assembler = new DeckAssembler(index, Settings);
    }

    public CardIndex Index { get; }

    public EngineSettings Settings { get; }

    public IReadOnlyList<AnalysisUnit> Units { get; }

    public FeasibilityResult Score(AnalysisUnit unit, Collection collection, Format? format) => _scorer.Score(unit, collection, format);

    public Deck Build(FeasibilityResult feasibility, Format? format, bool explain = true) => _assembler.Build(feasibility, format, explain);

    /// <summary>The deck of an explicit card list for the unit (an improved or saved deck), with owned copies from the collection.</summary>
    public Deck Evaluate(AnalysisUnit unit, IReadOnlyList<(Card Card, int Copies)> list, Collection collection, Format? format)
        => _assembler.Evaluate(Score(unit, collection, format), list, collection, format);

    /// <summary>A deck the player builds card by card (a <see cref="CustomDecks"/> unit): the chosen cards plus the mana base the engine adds.</summary>
    public Deck Complete(AnalysisUnit unit, IReadOnlyList<(Card Card, int Copies)> cards, Collection collection, Format? format, bool addLands = true)
        => _assembler.Complete(Score(unit, collection, format), cards, collection, format, addLands);

    /// <summary>
    /// Scores the units within reach of the collection, builds a deck for every one that passes its gate and ranks them by synergy.
    /// Two-color decks that barely use one color, and decks that mostly repeat a stronger deck of another archetype, are dropped.
    /// Themes the collection almost supports follow as misses. The first <paramref name="eagerLimit"/> decks come with explanations.
    /// </summary>
    public AnalysisResult AnalyzeAll(Collection collection, Format? format, int eagerLimit = int.MaxValue)
    {
        // Plans are always scored; a theme unit only when its colors hold enough of the theme's cards to pass (Reach 1).
        // For themes left without a buildable unit, only the closest unit is scored, to list it as a near miss.
        var owned = OwnedCardsByTag(collection, format);
        var scored = new List<FeasibilityResult>();
        var near = new Dictionary<ArchetypeDefinition, (AnalysisUnit Unit, double Reach)>();
        foreach (var unit in Units)
        {
            if (unit.Archetype.Theme is null)
            {
                scored.Add(Score(unit, collection, format));
                continue;
            }
            var reach = Reach(unit, owned);
            if (reach >= 1) scored.Add(Score(unit, collection, format));
            else if (reach >= 0.5 && (!near.TryGetValue(unit.Archetype, out var best) || reach > best.Reach)) near[unit.Archetype] = (unit, reach);
        }
        var passingArchetypes = scored.Where(f => f.PassesGate).Select(f => f.Unit.Archetype).ToHashSet();
        foreach (var (archetype, best) in near.OrderByDescending(kv => kv.Value.Reach).ThenBy(kv => kv.Key.Id, StringComparer.Ordinal))
            if (!passingArchetypes.Contains(archetype) && !scored.Any(f => f.Unit.Archetype == archetype)) scored.Add(Score(best.Unit, collection, format));

        var built = new Dictionary<string, Deck>(StringComparer.Ordinal);
        var merged = new List<string>();
        foreach (var f in scored)
        {
            if (!f.PassesGate) continue;
            var deck = Build(f, format, explain: false);
            if (f.Unit.ColorCount >= 2 && DeckAssembler.MinorColorCopies(deck) < Settings.Assembly.MinColorCopies) merged.Add(f.Unit.Id);
            else built[f.Unit.Id] = deck;
        }

        var passing = scored.Where(f => built.ContainsKey(f.Unit.Id)).ToList();
        passing.Sort((a, b) =>
        {
            var c = built[b.Unit.Id].Synergy.CompareTo(built[a.Unit.Id].Synergy);
            return c != 0 ? c : FeasibilityScorer.Compare(a, b);
        });

        // Humans, Soldiers and Warriors of the same colors are often one deck: keep the strongest.
        var kept = new Dictionary<Color, List<Deck>>();
        var duplicates = new Dictionary<string, string>(StringComparer.Ordinal);
        var ranked = new List<FeasibilityResult>();
        foreach (var f in passing)
        {
            var deck = built[f.Unit.Id];
            if (!kept.TryGetValue(deck.Unit.Colors, out var sameColors)) kept[deck.Unit.Colors] = sameColors = new List<Deck>();
            var twin = sameColors.FirstOrDefault(k => k.Unit.Archetype != deck.Unit.Archetype && Overlap(k, deck) >= Settings.Assembly.DuplicateOverlap);
            if (twin is not null)
            {
                duplicates[f.Unit.Id] = twin.Id;
                built.Remove(f.Unit.Id);
                continue;
            }
            sameColors.Add(deck);
            ranked.Add(f);
        }

        var buildable = ranked.Select(f => f.Unit.Archetype.Id).ToHashSet(StringComparer.Ordinal);
        ranked.AddRange(scored
            .Where(f => !f.PassesGate && !buildable.Contains(f.Unit.Archetype.Id))
            .GroupBy(f => f.Unit.Archetype.Id)
            .Select(g => g.OrderByDescending(Closeness).ThenBy(f => f, Comparer<FeasibilityResult>.Create(FeasibilityScorer.Compare)).First())
            .OrderByDescending(Closeness).ThenBy(f => f, Comparer<FeasibilityResult>.Create(FeasibilityScorer.Compare))
            .Take(Settings.Assembly.NearMisses));

        var decks = new Dictionary<string, Deck>(StringComparer.Ordinal);
        foreach (var f in ranked)
        {
            if (!f.PassesGate || decks.Count >= eagerLimit) continue;
            decks[f.Unit.Id] = Build(f, format);
        }
        var synergy = built.ToDictionary(kv => kv.Key, kv => kv.Value.Synergy, StringComparer.Ordinal);
        return new AnalysisResult { Ranked = ranked, Decks = decks, Built = built, Synergy = synergy, Merged = merged, Duplicates = duplicates };
    }

    /// <summary>Owned distinct nonbasic cards (legal in the format) per tag id, split by color identity (32 masks).</summary>
    private static Dictionary<int, int[]> OwnedCardsByTag(Collection collection, Format? format)
    {
        var counts = new Dictionary<int, int[]>();
        foreach (var owned in collection.Cards)
        {
            var card = owned.Card;
            if (card.IsBasicLand || (format is { } f && !card.IsLegal(f))) continue;
            foreach (var hit in card.Tags)
            {
                if (!counts.TryGetValue(hit.TagId, out var byIdentity)) counts[hit.TagId] = byIdentity = new int[32];
                byIdentity[(int)card.Identity]++;
            }
        }
        return counts;
    }

    /// <summary>Owned cards with the tag that the unit's colors can play.</summary>
    private static int Playable(Dictionary<int, int[]> owned, int tagId, Color colors)
    {
        if (tagId < 0 || !owned.TryGetValue(tagId, out var byIdentity)) return 0;
        var n = 0;
        for (var identity = 0; identity < 32; identity++)
            if ((identity & ~(int)colors) == 0) n += byIdentity[identity];
        return n;
    }

    /// <summary>
    /// How much of its weakest gate a theme unit's colors can play, by owned card counts (1 when every gate is met).
    /// Scoring every theme in every color (Cats in blue) would dominate the analysis time; counts rule most of them out first.
    /// </summary>
    private static double Reach(AnalysisUnit unit, Dictionary<int, int[]> owned)
    {
        var archetype = unit.Archetype;
        var reach = 1.0;
        foreach (var engine in archetype.Engines)
            if (engine.MinCards > 0) reach = Math.Min(reach, Playable(owned, engine.TagId, unit.Colors) / (double)engine.MinCards);
        if (archetype.LandGate is { TagId: >= 0 } gate && archetype.LandGateMinCopies > 0)
            reach = Math.Min(reach, Playable(owned, gate.TagId, unit.Colors) / (double)Math.Min(archetype.LandGateMinCopies, 8));
        return reach;
    }

    /// <summary>How far along the weakest gate is, 0-1 (1 when the unit passes).</summary>
    private static double Closeness(FeasibilityResult f)
        => f.Failures.Count == 0 ? 1 : f.Failures.Min(x => x.Need <= 0 ? 1 : Math.Min(1, x.Have / (double)x.Need));

    /// <summary>Shared spell copies as a share of the smaller deck's spells.</summary>
    public static double Overlap(Deck a, Deck b)
    {
        var copies = new Dictionary<int, int>();
        foreach (var e in a.Spells) copies[e.Card.Id] = e.Copies;
        var shared = 0;
        foreach (var e in b.Spells)
            if (copies.TryGetValue(e.Card.Id, out var n)) shared += Math.Min(n, e.Copies);
        var smaller = Math.Min(a.SpellCopies, b.SpellCopies);
        return smaller == 0 ? 0 : shared / (double)smaller;
    }
}
