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

    [GeneratedRegex(@"\{([WUBRG])\}")]
    private static partial Regex ColoredSymbol();

    [GeneratedRegex(@"\{(?:\d+|[WUBRGCX](?:/[WUBRGP])?)\}")]
    private static partial Regex ManaInCost();
}
