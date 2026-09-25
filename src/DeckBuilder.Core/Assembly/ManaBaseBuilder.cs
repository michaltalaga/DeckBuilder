using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Workflow;

namespace DeckBuilder.Core.Assembly;

public sealed class ManaBase
{
    public required List<DeckEntry> Nonbasics { get; init; }
    public required Dictionary<Color, int> Basics { get; init; }
    public required int[] Sources { get; init; }
    public required List<DeckWarning> Warnings { get; init; }
}

/// <summary>Picks owned nonbasic lands and splits the remaining land slots into basics by colored pip counts.</summary>
public static class ManaBaseBuilder
{
    public static ManaBase Build(AnalysisUnit unit, CandidatePool pool, IReadOnlyList<DeckEntry> spells, int landCount, AssemblySettings settings, CardIndex index)
    {
        var colors = unit.Colors;
        var archetype = unit.Archetype;
        index.TryGetTagId(TagKeys.EntersTapped, out var entersTapped);

        var scored = new List<(Candidate Candidate, double Score, bool Tapped, bool Preferred)>();
        foreach (var c in pool.Lands)
        {
            var card = c.Card;
            var produced = Colors.Count(card.Produced & colors);
            var preferred = archetype.LandPreference is { } pref && pref.Matches(card);
            var eligible = preferred || (unit.ColorCount >= 2 && produced >= 2);
            if (!eligible) continue;
            var score = 2.0 * produced + (preferred ? archetype.LandPreferenceBonus : 0);
            var tapped = entersTapped >= 0 && card.HasTag(entersTapped);
            if (tapped) score -= settings.EnterTappedPenalty;
            scored.Add((c, score, tapped, preferred));
        }

        // Tapped duals beat basics on colors but slow the deck down: past the cap, basics take the slot.
        var maxTapped = archetype.Lands.MaxTapped >= 0 ? archetype.Lands.MaxTapped : settings.MaxTappedLands;
        var tappedCopies = 0;

        var nonbasics = new List<DeckEntry>();
        var nonbasicCopies = 0;
        var limit = Math.Max(0, landCount - settings.NonbasicReserve);
        foreach (var (candidate, score, tapped, preferred) in scored
                     .OrderByDescending(s => s.Score)
                     .ThenBy(s => s.Candidate.Card.PopularityKey)
                     .ThenBy(s => s.Candidate.Card.Name, StringComparer.Ordinal))
        {
            if (nonbasicCopies >= limit) break;
            var take = Math.Min(candidate.MaxCopies, limit - nonbasicCopies);
            if (tapped && !preferred) take = Math.Min(take, maxTapped - tappedCopies);
            if (take <= 0) continue;
            if (tapped && !preferred) tappedCopies += take;
            var entry = new DeckEntry
            {
                Card = candidate.Card,
                Owned = candidate.Owned,
                Role = DeckRole.Land,
                Fit = candidate.Fit,
                Hits = candidate.Hits,
                LandScore = score,
            };
            entry.Copies = take;
            nonbasics.Add(entry);
            nonbasicCopies += take;
        }

        var basicsTotal = landCount - nonbasicCopies;
        var pips = new double[5];
        var doublePip = new bool[5];
        foreach (var e in spells)
        {
            for (var i = 0; i < 5; i++)
            {
                pips[i] += e.Copies * e.Card.Cost.PipWeights[i];
                if (e.Card.Cost.MonoPips[i] >= 2) doublePip[i] = true;
            }
        }
        var unitColors = Colors.Each(colors).ToArray();
        var pipSum = 0.0;
        foreach (var c in unitColors) pipSum += pips[Colors.IndexOf(c)];

        var basics = new Dictionary<Color, int>();
        if (unitColors.Length > 0)
        {
            var exact = new double[unitColors.Length];
            var counts = new int[unitColors.Length];
            var assigned = 0;
            for (var k = 0; k < unitColors.Length; k++)
            {
                var share = pipSum > 0 ? pips[Colors.IndexOf(unitColors[k])] / pipSum : 1.0 / unitColors.Length;
                exact[k] = basicsTotal * share;
                counts[k] = (int)Math.Floor(exact[k]);
                assigned += counts[k];
            }
            var order = Enumerable.Range(0, unitColors.Length).OrderByDescending(k => exact[k] - counts[k]).ThenBy(k => k).ToArray();
            for (var r = 0; r < basicsTotal - assigned; r++) counts[order[r % unitColors.Length]]++;

            // Floor: every used color gets a minimum number of sources, taken from the richest color.
            var sourcesOf = new int[unitColors.Length];
            for (var k = 0; k < unitColors.Length; k++) sourcesOf[k] = counts[k] + NonbasicSources(nonbasics, unitColors[k]);
            for (var k = 0; k < unitColors.Length; k++)
            {
                var used = pips[Colors.IndexOf(unitColors[k])] > 0;
                while (used && sourcesOf[k] < settings.MinSourcesPerColor)
                {
                    var donor = -1;
                    for (var d = 0; d < unitColors.Length; d++)
                    {
                        if (d == k || counts[d] == 0) continue;
                        if (sourcesOf[d] - 1 < settings.MinSourcesPerColor) continue;
                        if (donor < 0 || counts[d] > counts[donor]) donor = d;
                    }
                    if (donor < 0) break;
                    counts[donor]--;
                    sourcesOf[donor]--;
                    counts[k]++;
                    sourcesOf[k]++;
                }
            }
            for (var k = 0; k < unitColors.Length; k++) basics[unitColors[k]] = counts[k];
        }

        var sources = new int[5];
        for (var i = 0; i < 5; i++)
        {
            var color = Colors.Wubrg[i];
            sources[i] = basics.GetValueOrDefault(color) + NonbasicSources(nonbasics, color);
        }

        var warnings = new List<DeckWarning>();
        for (var i = 0; i < 5; i++)
        {
            if (doublePip[i] && (colors & Colors.Wubrg[i]) != 0 && sources[i] < settings.DoublePipSourcesWarning)
                warnings.Add(new DeckWarning(WarningKind.FewSources, Colors.Wubrg[i].ToString(), sources[i], settings.DoublePipSourcesWarning));
        }

        return new ManaBase { Nonbasics = nonbasics, Basics = basics, Sources = sources, Warnings = warnings };
    }

    private static int NonbasicSources(List<DeckEntry> nonbasics, Color color)
    {
        var n = 0;
        foreach (var e in nonbasics) if ((e.Card.Produced & color) != 0) n += e.Copies;
        return n;
    }
}
