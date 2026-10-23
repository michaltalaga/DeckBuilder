using System.Text.RegularExpressions;

namespace DeckBuilder.Core.Model;

/// <summary>Reading mana abilities from rules text.</summary>
public static partial class ManaText
{
    /// <summary>
    /// Colors a free mana ability names by symbol: "{T}: Add {R} or {W}." gives RW, "{T}: Add {W}." and "{T}: Add {R}." too.
    /// "Any color" and abilities that cost mana ("{1}, {T}: Add …") name none.
    /// </summary>
    public static Color NamedColors(string text)
    {
        var colors = Color.None;
        foreach (var line in text.Split('\n'))
        {
            var add = line.IndexOf("Add ", StringComparison.Ordinal);
            if (add < 0) continue;
            var colon = line.LastIndexOf(':', add);
            if (colon > 0 && ManaInCost().IsMatch(line[..colon])) continue;
            foreach (Match m in ColoredSymbol().Matches(line[add..])) colors |= Colors.Parse(m.Groups[1].Value);
        }
        return colors;
    }

    /// <summary>
    /// Whether a land's rules text has it, or the land it fetches, enter tapped, always or unless something holds ("This land enters
    /// tapped unless you control a Swamp."): either way it is slow when it matters most.
    /// </summary>
    public static bool EntersTapped(string text) => EntersTappedPattern().IsMatch(text);

    /// <summary>
    /// Colors a land fetches as basic lands: all five for "a basic land card" (Evolving Wilds), the named types for "a Forest or Island
    /// card". A fetched basic is a source of its color, as Arena players and Karsten's counts treat it.
    /// </summary>
    public static Color Fetches(string text)
    {
        if (AnyBasicSearch().IsMatch(text)) return Color.W | Color.U | Color.B | Color.R | Color.G;
        var colors = Color.None;
        foreach (Match m in TypedSearch().Matches(text))
            for (var g = 1; g < m.Groups.Count; g++)
                foreach (Capture type in m.Groups[g].Captures)
                    if (Colors.TryBasicLandColor(type.Value, out var color)) colors |= color;
        return colors;
    }

    [GeneratedRegex(@"\{([WUBRG])\}")]
    private static partial Regex ColoredSymbol();

    [GeneratedRegex(@"\benters(?: the battlefield)? tapped\b|\bonto the battlefield tapped\b", RegexOptions.IgnoreCase)]
    private static partial Regex EntersTappedPattern();

    [GeneratedRegex(@"search your library for an? basic land card", RegexOptions.IgnoreCase)]
    private static partial Regex AnyBasicSearch();

    [GeneratedRegex(@"search your library for an? (?:basic )?(Plains|Island|Swamp|Mountain|Forest)(?:(?:,| or|, or) (Plains|Island|Swamp|Mountain|Forest))* card", RegexOptions.IgnoreCase)]
    private static partial Regex TypedSearch();

    [GeneratedRegex(@"\{(?:\d+|[WUBRGCX](?:/[WUBRGP])?)\}")]
    private static partial Regex ManaInCost();
}
