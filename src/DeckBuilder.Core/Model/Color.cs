namespace DeckBuilder.Core.Model;

/// <summary>Bit flags for the five colors; a value of <see cref="None"/> means colorless.</summary>
[Flags]
public enum Color
{
    None = 0,
    W = 1,
    U = 2,
    B = 4,
    R = 8,
    G = 16,
}

public static class Colors
{
    public static readonly Color[] Wubrg = [Color.W, Color.U, Color.B, Color.R, Color.G];

    public static Color Parse(char c) => char.ToUpperInvariant(c) switch
    {
        'W' => Color.W,
        'U' => Color.U,
        'B' => Color.B,
        'R' => Color.R,
        'G' => Color.G,
        _ => Color.None,
    };

    /// <summary>Parses a color code such as "WU", "b" or "" (colorless). Unknown letters are ignored.</summary>
    public static Color Parse(string? code)
    {
        var result = Color.None;
        if (code is null) return result;
        foreach (var ch in code) result |= Parse(ch);
        return result;
    }

    public static Color FromList(IEnumerable<string>? list)
    {
        var result = Color.None;
        if (list is null) return result;
        foreach (var s in list) result |= Parse(s);
        return result;
    }

    /// <summary>Canonical WUBRG code; "C" for colorless.</summary>
    public static string ToCode(Color c)
    {
        if (c == Color.None) return "C";
        Span<char> buf = stackalloc char[5];
        var n = 0;
        foreach (var color in Wubrg)
            if ((c & color) != 0) buf[n++] = Letter(color);
        return new string(buf[..n]);
    }

    public static char Letter(Color c) => c switch
    {
        Color.W => 'W',
        Color.U => 'U',
        Color.B => 'B',
        Color.R => 'R',
        Color.G => 'G',
        _ => 'C',
    };

    public static int Count(Color c)
    {
        var n = 0;
        foreach (var color in Wubrg) if ((c & color) != 0) n++;
        return n;
    }

    public static bool IsSubsetOf(Color a, Color b) => (a & ~b) == 0;

    public static IEnumerable<Color> Each(Color c)
    {
        foreach (var color in Wubrg) if ((c & color) != 0) yield return color;
    }

    /// <summary>Index 0..4 in WUBRG order; -1 for anything that is not a single color.</summary>
    public static int IndexOf(Color c) => c switch
    {
        Color.W => 0,
        Color.U => 1,
        Color.B => 2,
        Color.R => 3,
        Color.G => 4,
        _ => -1,
    };

    public static string BasicLandName(Color c) => c switch
    {
        Color.W => "Plains",
        Color.U => "Island",
        Color.B => "Swamp",
        Color.R => "Mountain",
        Color.G => "Forest",
        _ => "Wastes",
    };

    public static bool TryBasicLandColor(string name, out Color color)
    {
        color = name switch
        {
            "Plains" => Color.W,
            "Island" => Color.U,
            "Swamp" => Color.B,
            "Mountain" => Color.R,
            "Forest" => Color.G,
            _ => Color.None,
        };
        return color != Color.None;
    }
}
