using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Workflow;

/// <summary>One archetype in one color combination, e.g. Aristocrats in BW.</summary>
public sealed record AnalysisUnit(ArchetypeDefinition Archetype, Color Colors)
{
    public string Id => Archetype.Id + "-" + Model.Colors.ToCode(Colors);

    public string ColorCode => Model.Colors.ToCode(Colors);

    public int ColorCount => Model.Colors.Count(Colors);

    /// <summary>Every color of the unit for strategies built in any color; otherwise the archetype's core color.</summary>
    public Color CoreColor => Archetype.Colors.IsAnyCore ? Colors : Archetype.Colors.CoreColor;

    /// <summary>Splash colors, whose double pips the pool penalizes.</summary>
    public Color SecondaryColors => Colors & ~CoreColor;
}

public static class AnalysisPlanner
{
    /// <summary>
    /// Mono core color, then core + each allowed secondary, then core + pairs when the archetype allows three colors.
    /// A strategy with any core gets every mono color and every combination up to its maximum.
    /// </summary>
    public static List<AnalysisUnit> PlanUnits(IEnumerable<ArchetypeDefinition> archetypes)
    {
        var units = new List<AnalysisUnit>();
        foreach (var archetype in archetypes)
        {
            if (archetype.Colors.IsAnyCore)
            {
                var all = Colors.Wubrg;
                foreach (var a in all) units.Add(new AnalysisUnit(archetype, a));
                for (var i = 0; i < all.Length && archetype.Colors.MaxColors >= 2; i++)
                    for (var j = i + 1; j < all.Length; j++)
                        units.Add(new AnalysisUnit(archetype, all[i] | all[j]));
                for (var i = 0; i < all.Length && archetype.Colors.MaxColors >= 3; i++)
                    for (var j = i + 1; j < all.Length; j++)
                        for (var k = j + 1; k < all.Length; k++)
                            units.Add(new AnalysisUnit(archetype, all[i] | all[j] | all[k]));
                continue;
            }
            var core = archetype.Colors.CoreColor;
            if (core == Color.None || Colors.Count(core) != 1) continue;
            var secondaries = Colors.Each(archetype.Colors.SecondaryColors & ~core).ToArray();
            units.Add(new AnalysisUnit(archetype, core));
            if (archetype.Colors.MaxColors >= 2)
            {
                foreach (var s in secondaries) units.Add(new AnalysisUnit(archetype, core | s));
            }
            if (archetype.Colors.MaxColors >= 3)
            {
                for (var i = 0; i < secondaries.Length; i++)
                    for (var j = i + 1; j < secondaries.Length; j++)
                        units.Add(new AnalysisUnit(archetype, core | secondaries[i] | secondaries[j]));
            }
        }
        return units;
    }
}
