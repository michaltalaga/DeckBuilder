using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Workflow;

/// <summary>One archetype in one color combination, e.g. Aristocrats in BW.</summary>
public sealed record AnalysisUnit(ArchetypeDefinition Archetype, Color Colors)
{
    public string Id => Archetype.Id + "-" + Model.Colors.ToCode(Colors);

    public string ColorCode => Model.Colors.ToCode(Colors);

    public int ColorCount => Model.Colors.Count(Colors);

    public Color CoreColor => Archetype.Colors.CoreColor;

    public Color SecondaryColors => Colors & ~CoreColor;
}

public static class AnalysisPlanner
{
    /// <summary>Mono core color, then core + each allowed secondary, then core + pairs when the archetype allows three colors.</summary>
    public static List<AnalysisUnit> PlanUnits(IEnumerable<ArchetypeDefinition> archetypes)
    {
        var units = new List<AnalysisUnit>();
        foreach (var archetype in archetypes)
        {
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
