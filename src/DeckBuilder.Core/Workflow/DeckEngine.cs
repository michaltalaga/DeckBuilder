using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Workflow;

public sealed class AnalysisResult
{
    public required IReadOnlyList<FeasibilityResult> Ranked { get; init; }
    public required IReadOnlyDictionary<string, Deck> Decks { get; init; }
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

    public Deck Build(FeasibilityResult feasibility, Format? format) => _assembler.Build(feasibility, format);

    /// <summary>Scores every unit and builds a deck for every unit that passes its gate (up to <paramref name="eagerLimit"/> in rank order).</summary>
    public AnalysisResult AnalyzeAll(Collection collection, Format? format, int eagerLimit = int.MaxValue)
    {
        var ranked = Units.Select(u => Score(u, collection, format)).ToList();
        ranked.Sort(FeasibilityScorer.Compare);
        var decks = new Dictionary<string, Deck>();
        var built = 0;
        foreach (var f in ranked)
        {
            if (!f.PassesGate || built >= eagerLimit) continue;
            decks[f.Unit.Id] = Build(f, format);
            built++;
        }
        return new AnalysisResult { Ranked = ranked, Decks = decks };
    }
}
