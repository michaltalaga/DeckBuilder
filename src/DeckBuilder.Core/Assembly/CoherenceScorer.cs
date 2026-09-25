using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Assembly;

/// <summary>0-100 measure of how much of the deck works with its engines.</summary>
public static class CoherenceScorer
{
    public static CoherenceResult Score(Deck deck, CoherenceSettings settings)
    {
        var spellCopies = deck.SpellCopies;
        var synergyCopies = 0;
        var engineCopies = 0;
        foreach (var e in deck.Spells)
        {
            var synergy = false;
            var engine = false;
            foreach (var h in e.Hits)
            {
                if (h.Group is SelectorGroup.Engine or SelectorGroup.Payoff or SelectorGroup.Fuel) synergy = true;
                if (h.Group == SelectorGroup.Engine) engine = true;
            }
            // A rated card works with the plan when its fit is good, whatever selectors it matched.
            if (e.RatedFit >= 0) synergy = e.RatedFit >= settings.RatedSynergyFit;
            if (synergy) synergyCopies += e.Copies;
            if (engine) engineCopies += e.Copies;
        }

        var synergyScore = spellCopies == 0 ? 0 : synergyCopies / (double)spellCopies;
        var engineDensity = Math.Min(1.0, engineCopies / (double)Math.Max(1, settings.EngineCopiesNorm));

        var diff = 0;
        for (var b = 0; b < deck.Curve.Length; b++) diff += Math.Abs(deck.Curve[b] - deck.CurveTarget[b]);
        var curveFit = spellCopies == 0 ? 0 : Math.Max(0, 1.0 - diff / (2.0 * spellCopies));

        var manaQuality = 1.0;
        if (deck.Unit.ColorCount >= 2)
        {
            foreach (var color in Colors.Each(deck.Unit.Colors))
            {
                var pips = 0.0;
                foreach (var e in deck.Spells) pips += e.Copies * e.Card.Cost.PipWeight(color);
                if (pips <= 0) continue;
                manaQuality = Math.Min(manaQuality, Math.Min(1.0, deck.SourcesFor(color) / (double)Math.Max(1, settings.SourcesNorm)));
            }
        }

        var total = 100.0 * (settings.Synergy * synergyScore + settings.EngineDensity * engineDensity + settings.CurveFit * curveFit + settings.ManaQuality * manaQuality);
        return new CoherenceResult
        {
            Total = Math.Round(total, 1),
            Synergy = Math.Round(synergyScore, 3),
            EngineDensity = Math.Round(engineDensity, 3),
            CurveFit = Math.Round(curveFit, 3),
            ManaQuality = Math.Round(manaQuality, 3),
        };
    }
}
