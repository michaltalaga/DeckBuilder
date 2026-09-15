using System.Globalization;
using System.Text;

namespace DeckBuilder.Core.Matching;

/// <summary>Normalizes card names for lookup: no diacritics, lower case, letters/digits/spaces only.</summary>
public static class NameKey
{
    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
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

    /// <summary>Normalized front-face part of a name ("fire" for "Fire // Ice").</summary>
    public static string FrontFace(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var slash = name.IndexOf("//", StringComparison.Ordinal);
        return Normalize(slash < 0 ? name : name[..slash]);
    }
}
