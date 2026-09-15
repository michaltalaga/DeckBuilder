using System.Globalization;

namespace DeckBuilder.Core.Model;

/// <summary>A parsed mana cost such as "{2}{W/U}{X}".</summary>
public sealed class ManaCost
{
    public static readonly ManaCost Empty = new("", 0, 0, false, new double[5], new int[5], Color.None);

    private ManaCost(string text, int manaValue, int generic, bool hasX, double[] pipWeights, int[] monoPips, Color colors)
    {
        Text = text;
        ManaValue = manaValue;
        Generic = generic;
        HasX = hasX;
        PipWeights = pipWeights;
        MonoPips = monoPips;
        Colors = colors;
    }

    public string Text { get; }

    /// <summary>Mana value with X counted as 0.</summary>
    public int ManaValue { get; }

    public int Generic { get; }

    public bool HasX { get; }

    /// <summary>Weighted colored pips per color in WUBRG order: mono symbol 1, hybrid 0.5 per color, phyrexian 1.</summary>
    public double[] PipWeights { get; }

    /// <summary>Count of pure single-color symbols per color in WUBRG order.</summary>
    public int[] MonoPips { get; }

    /// <summary>Colors that appear anywhere in the cost.</summary>
    public Color Colors { get; }

    public double PipWeight(Color color)
    {
        var i = Model.Colors.IndexOf(color);
        return i < 0 ? 0 : PipWeights[i];
    }

    public int MonoPipCount(Color color)
    {
        var i = Model.Colors.IndexOf(color);
        return i < 0 ? 0 : MonoPips[i];
    }

    /// <summary>Parses a Scryfall mana cost string. For "A // B" strings only the first face is parsed.</summary>
    public static ManaCost Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Empty;
        var slash = text.IndexOf("//", StringComparison.Ordinal);
        if (slash >= 0) text = text[..slash];
        text = text.Trim();
        if (text.Length == 0) return Empty;

        var manaValue = 0;
        var generic = 0;
        var hasX = false;
        var weights = new double[5];
        var mono = new int[5];
        var colors = Color.None;

        var pos = 0;
        while (pos < text.Length)
        {
            var open = text.IndexOf('{', pos);
            if (open < 0) break;
            var close = text.IndexOf('}', open + 1);
            if (close < 0) break;
            var symbol = text.Substring(open + 1, close - open - 1).ToUpperInvariant();
            pos = close + 1;

            if (symbol.Length == 0) continue;
            if (int.TryParse(symbol, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                generic += number;
                manaValue += number;
                continue;
            }

            switch (symbol)
            {
                case "X":
                case "Y":
                case "Z":
                    hasX = true;
                    continue;
                case "C":
                case "S":
                    manaValue += 1;
                    continue;
            }

            var parts = symbol.Split('/');
            var phyrexian = parts[^1] == "P";
            var colorParts = parts.Where(p => p != "P").ToArray();
            if (colorParts.Length == 0) continue;

            var twobrid = colorParts.Length == 2 && colorParts[0] == "2";
            if (twobrid)
            {
                var c = Model.Colors.Parse(colorParts[1]);
                if (c == Color.None) continue;
                weights[Model.Colors.IndexOf(c)] += 0.5;
                colors |= c;
                manaValue += 2;
                continue;
            }

            var parsed = new List<Color>();
            foreach (var p in colorParts)
            {
                var c = Model.Colors.Parse(p);
                if (c != Color.None) parsed.Add(c);
            }
            if (parsed.Count == 0)
            {
                // Half mana, infinity and other Un-set symbols: count one mana, no color.
                manaValue += 1;
                continue;
            }

            manaValue += 1;
            var share = parsed.Count == 1 ? 1.0 : 1.0 / parsed.Count;
            foreach (var c in parsed)
            {
                var i = Model.Colors.IndexOf(c);
                weights[i] += share;
                colors |= c;
                if (parsed.Count == 1 && !phyrexian) mono[i] += 1;
            }
        }

        return new ManaCost(text, manaValue, generic, hasX, weights, mono, colors);
    }
}
