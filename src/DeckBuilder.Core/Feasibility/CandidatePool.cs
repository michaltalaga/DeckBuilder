using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Workflow;

namespace DeckBuilder.Core.Feasibility;

public enum SelectorGroup
{
    Engine = 0,
    Payoff = 1,
    Fuel = 2,
    Support = 3,
    Avoid = 4,
}

public sealed record SelectorHit(SelectorGroup Group, Selector Selector);

/// <summary>An owned card that may go into a deck of one analysis unit, with its archetype fit.</summary>
public sealed class Candidate
{
    public required OwnedCard Owned { get; init; }
    public required int MaxCopies { get; init; }
    /// <summary>Sum of matching selector weights (avoid selectors are negative).</summary>
    public required double Fit { get; init; }
    /// <summary>Penalty for double pips of a splash color; 0 in mono variants.</summary>
    public required double PipPenalty { get; init; }
    public required bool HardExcluded { get; init; }
    public required IReadOnlyList<SelectorHit> Hits { get; init; }
    /// <summary>The card's rated fit for this archetype, 0-10; -1 when the card is not rated.</summary>
    public int RatedFit { get; init; } = -1;

    public Card Card => Owned.Card;

    public bool IsRated => RatedFit >= 0;

    /// <summary>What picks compare: the rated fit when there is one, otherwise the selector fit.</summary>
    public double Value => IsRated ? RatedFit : Fit;

    public bool HasGroup(SelectorGroup group)
    {
        foreach (var h in Hits) if (h.Group == group) return true;
        return false;
    }
}

public sealed class CandidatePool
{
    private CandidatePool(AnalysisUnit unit, IReadOnlyList<Candidate> spells, IReadOnlyList<Candidate> lands)
    {
        Unit = unit;
        Spells = spells;
        Lands = lands;
    }

    public AnalysisUnit Unit { get; }

    /// <summary>Nonland candidates that are not hard-excluded, in card id order.</summary>
    public IReadOnlyList<Candidate> Spells { get; }

    /// <summary>Owned nonbasic lands within the color identity, in card id order.</summary>
    public IReadOnlyList<Candidate> Lands { get; }

    public static CandidatePool Build(AnalysisUnit unit, Collection collection, Format? format)
    {
        var archetype = unit.Archetype;
        var spells = new List<Candidate>();
        var lands = new List<Candidate>();
        var splash = unit.SecondaryColors;

        foreach (var owned in collection.Cards.OrderBy(c => c.Card.Id))
        {
            var card = owned.Card;
            if (card.IsBasicLand) continue;
            if (!Colors.IsSubsetOf(card.Identity, unit.Colors)) continue;
            if (format is { } f && !card.IsLegal(f)) continue;

            var maxCopies = Math.Min(4, owned.Quantity);
            if (format is { } rf && card.IsRestricted(rf)) maxCopies = Math.Min(1, maxCopies);
            if (maxCopies <= 0) continue;

            var hits = new List<SelectorHit>();
            var fit = 0.0;
            var hardExcluded = false;
            Collect(SelectorGroup.Engine, archetype.Engines);
            Collect(SelectorGroup.Payoff, archetype.Payoffs);
            Collect(SelectorGroup.Fuel, archetype.Fuel);
            Collect(SelectorGroup.Support, archetype.Support);
            Collect(SelectorGroup.Avoid, archetype.Avoid);

            var pipPenalty = 0.0;
            if (splash != Color.None)
            {
                foreach (var color in Colors.Each(splash))
                {
                    if (card.Cost.MonoPipCount(color) >= 2)
                    {
                        pipPenalty = archetype.Weights.SecondaryDoublePip;
                        break;
                    }
                }
            }

            var candidate = new Candidate
            {
                Owned = owned,
                MaxCopies = maxCopies,
                Fit = fit,
                PipPenalty = pipPenalty,
                HardExcluded = hardExcluded,
                Hits = hits,
                RatedFit = card.FitFor(archetype.Ordinal),
            };

            if (card.IsLand) lands.Add(candidate);
            else if (!hardExcluded) spells.Add(candidate);

            void Collect(SelectorGroup group, Selector[] selectors)
            {
                foreach (var selector in selectors)
                {
                    if (!selector.Matches(card)) continue;
                    hits.Add(new SelectorHit(group, selector));
                    fit += selector.Weight;
                    if (group == SelectorGroup.Avoid && selector.HardExclude) hardExcluded = true;
                }
            }
        }

        return new CandidatePool(unit, spells, lands);
    }
}
