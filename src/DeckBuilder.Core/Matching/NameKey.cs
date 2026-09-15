using System.Globalization;
using System.Text;

namespace DeckBuilder.Core.Matching;

/// <summary>Normalizes card names for lookup: no diacritics, lower case, letters/digits/spaces only.</summary>
public static class NameKey
{
    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        if (IsAscii(name)) return NormalizeAscii(name);
        var decomposed = name.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        var lastSpace = true;
        foreach (var ch in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark) continue;

            char c;
            if (ch is 'æ' or 'Æ')
            {
                Append('a');
                c = 'e';
            }
            else if (char.IsLetterOrDigit(ch))
            {
                c = char.ToLowerInvariant(ch);
            }
            else
            {
                // Punctuation, apostrophes, slashes and dashes become a single space.
                c = ' ';
            }
            Append(c);
        }
        return sb.ToString().TrimEnd();

        void Append(char c)
        {
            if (c == ' ')
            {
                if (lastSpace) return;
                lastSpace = true;
                sb.Append(' ');
                return;
            }
            lastSpace = false;
            sb.Append(c);
        }
    }

    private static bool IsAscii(string s)
    {
        foreach (var ch in s) if (ch > 127) return false;
        return true;
    }

    /// <summary>Same result as the Unicode path for pure-ASCII names, without normalization or category lookups (most card names).</summary>
    private static string NormalizeAscii(string name)
    {
        Span<char> buffer = name.Length <= 128 ? stackalloc char[name.Length] : new char[name.Length];
        var n = 0;
        var lastSpace = true;
        foreach (var ch in name)
        {
            char c;
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') c = ch;
            else if (ch is >= 'A' and <= 'Z') c = (char)(ch + 32);
            else c = ' ';
            if (c == ' ')
            {
                if (lastSpace) continue;
                lastSpace = true;
                buffer[n++] = ' ';
                continue;
            }
            lastSpace = false;
            buffer[n++] = c;
        }
        while (n > 0 && buffer[n - 1] == ' ') n--;
        return new string(buffer[..n]);
    }

    /// <summary>Normalized front-face part of a name ("fire" for "Fire // Ice").</summary>
    public static string FrontFace(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var slash = name.IndexOf("//", StringComparison.Ordinal);
        return Normalize(slash < 0 ? name : name[..slash]);
    }
}
