using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Workflow;

namespace DeckBuilder.Core.Feasibility;

public sealed record GateFailure(Selector Selector, int Have, int Need);

public sealed class FeasibilityResult
{
    public required AnalysisUnit Unit { get; init; }
    public required CandidatePool Pool { get; init; }
    public required bool PassesGate { get; init; }
    /// <summary>0-100.</summary>
    public required double Score { get; init; }
    public required double Engine { get; init; }
    public required double Payoff { get; init; }
    public required double Fuel { get; init; }
    public required double Support { get; init; }
    public required double Depth { get; init; }
    public required double Mana { get; init; }
    public required IReadOnlyList<GateFailure> Failures { get; init; }
    public required int EngineCopies { get; init; }
    public required int PayoffCopies { get; init; }
    public required int FuelCopies { get; init; }
    public required int RemovalCopies { get; init; }
    public required int DepthCopies { get; init; }
    public required int DualCopies { get; init; }
}

/// <summary>Scores how well a collection supports one analysis unit.</summary>
public sealed class FeasibilityScorer
{
    private readonly FeasibilitySettings _settings;

    public FeasibilityScorer(EngineSettings settings)
    {
        _settings = settings.Feasibility;
    }

    public FeasibilityResult Score(AnalysisUnit unit, Collection collection, Format? format)
    {
        var pool = CandidatePool.Build(unit, collection, format);
        var archetype = unit.Archetype;
        var failures = new List<GateFailure>();

        var engineSum = 0.0;
        var engineCopiesTotal = 0;
        foreach (var engine in archetype.Engines)
        {
            var copies = 0;
            var distinct = 0;
            foreach (var c in pool.Spells)
            {
                if (!HasSelector(c, SelectorGroup.Engine, engine)) continue;
                copies += c.MaxCopies;
                distinct++;
            }
            engineCopiesTotal += copies;
            if (engine.MinCards > 0 && distinct < engine.MinCards) failures.Add(new GateFailure(engine, distinct, engine.MinCards));
            engineSum += Math.Min(1.0, copies / (double)Math.Max(1, _settings.EngineCopiesNorm));
        }
        var engineScore = archetype.Engines.Length == 0 ? 1.0 : engineSum / archetype.Engines.Length;

        if (archetype.LandGate is { } landGate && archetype.LandGateMinCopies > 0)
        {
            var landCopies = pool.Lands.Where(c => landGate.Matches(c.Card)).Sum(c => c.MaxCopies);
            if (landCopies < archetype.LandGateMinCopies) failures.Add(new GateFailure(landGate, landCopies, archetype.LandGateMinCopies));
        }

        var payoffCopies = pool.Spells.Where(c => c.HasGroup(SelectorGroup.Payoff)).Sum(c => c.MaxCopies);
        var fuelCopies = pool.Spells.Where(c => c.HasGroup(SelectorGroup.Fuel)).Sum(c => c.MaxCopies);
        var removalCopies = pool.Spells.Where(c => (c.Card.Roles & Role.Removal) != 0).Sum(c => c.MaxCopies);
        var depthCopies = pool.Spells.Where(c => c.Fit > 0).Sum(c => c.MaxCopies);
        var dualCopies = pool.Lands.Where(c => Colors.Count(c.Card.Produced & unit.Colors) >= 2).Sum(c => c.MaxCopies);

        var payoffScore = archetype.Payoffs.Length == 0 ? 1.0 : Math.Min(1.0, payoffCopies / (double)Math.Max(1, _settings.PayoffCopiesNorm));
        var fuelScore = Math.Min(1.0, fuelCopies / (double)Math.Max(1, _settings.FuelCopiesNorm));
        var supportScore = Math.Min(1.0, removalCopies / (double)Math.Max(1, _settings.RemovalCopiesNorm));
        var depthScore = Math.Min(1.0, depthCopies / (double)Math.Max(1, _settings.DepthCardsNorm));
        var manaScore = unit.ColorCount switch
        {
            <= 1 => 1.0,
            2 => _settings.TwoColorManaBase + (1 - _settings.TwoColorManaBase) * Math.Min(1.0, dualCopies / (double)Math.Max(1, _settings.DualCopiesNorm)),
            _ => _settings.ThreeColorManaBase + (1 - _settings.ThreeColorManaBase) * Math.Min(1.0, dualCopies / (double)Math.Max(1, 2 * _settings.DualCopiesNorm)),
        };

        var score = 100.0 * (
            _settings.EngineWeight * engineScore +
            _settings.PayoffWeight * payoffScore +
            _settings.FuelWeight * fuelScore +
            _settings.SupportWeight * supportScore +
            _settings.DepthWeight * depthScore +
            _settings.ManaWeight * manaScore);

        return new FeasibilityResult
        {
            Unit = unit,
            Pool = pool,
            PassesGate = failures.Count == 0 && pool.Spells.Count > 0,
            Score = Math.Round(score, 1),
            Engine = engineScore,
            Payoff = payoffScore,
            Fuel = fuelScore,
            Support = supportScore,
            Depth = depthScore,
            Mana = manaScore,
            Failures = failures,
            EngineCopies = engineCopiesTotal,
            PayoffCopies = payoffCopies,
            FuelCopies = fuelCopies,
            RemovalCopies = removalCopies,
            DepthCopies = depthCopies,
            DualCopies = dualCopies,
        };
    }

    private static bool HasSelector(Candidate c, SelectorGroup group, Selector selector)
    {
        foreach (var h in c.Hits) if (h.Group == group && ReferenceEquals(h.Selector, selector)) return true;
        return false;
    }

    /// <summary>Ranking order: gate passed first, then score, then fewer colors, then WUBRG code, then archetype id.</summary>
    public static int Compare(FeasibilityResult a, FeasibilityResult b)
    {
        var c = b.PassesGate.CompareTo(a.PassesGate);
        if (c != 0) return c;
        c = b.Score.CompareTo(a.Score);
        if (c != 0) return c;
        c = a.Unit.ColorCount.CompareTo(b.Unit.ColorCount);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.Unit.ColorCode, b.Unit.ColorCode);
        if (c != 0) return c;
        return string.CompareOrdinal(a.Unit.Archetype.Id, b.Unit.Archetype.Id);
    }
}
