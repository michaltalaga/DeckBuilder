using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Workflow;

public sealed class AnalysisResult
{
    /// <summary>Buildable units by deck strength, then the ones that fail their gate.</summary>
    public required IReadOnlyList<FeasibilityResult> Ranked { get; init; }
    /// <summary>Built decks of the first units (the eager limit); the others build on demand.</summary>
    public required IReadOnlyDictionary<string, Deck> Decks { get; init; }
    /// <summary>Deck strength (0-100) of every buildable unit, by unit id.</summary>
    public required IReadOnlyDictionary<string, double> Strength { get; init; }
    /// <summary>Two-color units dropped because their deck barely used one color (the mono-color unit covers them).</summary>
    public required IReadOnlyList<string> Merged { get; init; }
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

    /// <summary>
    /// Scores every unit, builds a deck for every unit that passes its gate and ranks them by deck strength.
    /// Two-color decks that barely use one color are dropped; the first <paramref name="eagerLimit"/> decks are returned.
    /// </summary>
    public AnalysisResult AnalyzeAll(Collection collection, Format? format, int eagerLimit = int.MaxValue)
    {
        var scored = Units.Select(u => Score(u, collection, format)).ToList();
        var built = new Dictionary<string, Deck>(StringComparer.Ordinal);
        var merged = new List<string>();
        foreach (var f in scored)
        {
            if (!f.PassesGate) continue;
            var deck = Build(f, format, explain: false);
            if (f.Unit.ColorCount >= 2 && DeckAssembler.MinorColorCopies(deck) < Settings.Assembly.MinColorCopies) merged.Add(f.Unit.Id);
            else built[f.Unit.Id] = deck;
        }

        var ranked = scored.Where(f => !f.PassesGate || built.ContainsKey(f.Unit.Id)).ToList();
        ranked.Sort((a, b) =>
        {
            var c = b.PassesGate.CompareTo(a.PassesGate);
            if (c != 0 || !a.PassesGate) return c != 0 ? c : FeasibilityScorer.Compare(a, b);
            c = built[b.Unit.Id].Strength.CompareTo(built[a.Unit.Id].Strength);
            return c != 0 ? c : FeasibilityScorer.Compare(a, b);
        });

        var decks = new Dictionary<string, Deck>(StringComparer.Ordinal);
        foreach (var f in ranked)
        {
            if (!f.PassesGate || decks.Count >= eagerLimit) continue;
            decks[f.Unit.Id] = Build(f, format);
        }
        var strength = built.ToDictionary(kv => kv.Key, kv => kv.Value.Strength, StringComparer.Ordinal);
        return new AnalysisResult { Ranked = ranked, Decks = decks, Strength = strength, Merged = merged };
    }
}
