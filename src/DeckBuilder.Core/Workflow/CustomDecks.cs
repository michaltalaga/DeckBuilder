using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Workflow;

/// <summary>
/// Decks the player builds from nothing, card by card: no theme and no minimums, just cards in some colors. Their unit id is
/// <see cref="Prefix"/> plus the colors ("custom-WB", "custom-C" when colorless), so every deck endpoint takes them like a theme unit.
/// </summary>
public static class CustomDecks
{
    public const string Prefix = "custom-";

    public static string UnitId(Color colors) => Prefix + Colors.ToCode(colors);

    public static bool TryParseUnitId(string? id, out Color colors)
    {
        colors = Color.None;
        if (id is null || !id.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var code = id[Prefix.Length..];
        if (code.Length == 0 || code.Any(c => "WUBRGC".IndexOf(c) < 0)) return false;
        colors = Colors.Parse(code);
        return true;
    }

    /// <summary>The unit of a custom deck in the given colors: the curve and land range themes use, nothing else.</summary>
    public static AnalysisUnit Unit(CardIndex index, Color colors) => new(Archetype(index), colors);

    private static ArchetypeDefinition Archetype(CardIndex index)
    {
        // Every theme shares the curve and land range of config/themes.yaml.
        var template = index.Themes.Count > 0 ? index.Themes[0] : null;
        return new ArchetypeDefinition
        {
            Id = "custom",
            Name = LocalizedText.Of("Your deck", "Twoja talia"),
            Description = LocalizedText.Of("A deck you build card by card.", "Talia budowana karta po karcie."),
            Colors = new ColorRule { Core = ColorRule.AnyCore, MaxColors = 5 },
            Curve = template?.Curve ?? [new() { Bucket = "1", Count = 4 }, new() { Bucket = "2", Count = 10 }, new() { Bucket = "3", Count = 9 }, new() { Bucket = "4", Count = 7 }, new() { Bucket = "5+", Count = 4 }],
            Lands = template?.Lands ?? new LandRange(),
            Weights = template?.Weights ?? new AssemblyWeights(),
        };
    }
}
