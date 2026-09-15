namespace DeckBuilder.Core.Model;

/// <summary>Constructed formats supported by the legality filter; the order fixes the bit layout of the legality mask.</summary>
public enum Format
{
    Standard = 0,
    Pioneer = 1,
    Modern = 2,
    Legacy = 3,
    Vintage = 4,
    Pauper = 5,
    Commander = 6,
}

public static class Formats
{
    public static readonly string[] Keys = ["standard", "pioneer", "modern", "legacy", "vintage", "pauper", "commander"];

    public static readonly Format[] All = [Format.Standard, Format.Pioneer, Format.Modern, Format.Legacy, Format.Vintage, Format.Pauper, Format.Commander];

    public static string Key(Format f) => Keys[(int)f];

    public static int LegalBit(Format f) => 1 << (2 * (int)f);

    public static int RestrictedBit(Format f) => 1 << (2 * (int)f + 1);

    public static bool TryParse(string? key, out Format format)
    {
        format = Format.Standard;
        if (string.IsNullOrWhiteSpace(key)) return false;
        var k = key.Trim().ToLowerInvariant();
        for (var i = 0; i < Keys.Length; i++)
        {
            if (Keys[i] == k)
            {
                format = (Format)i;
                return true;
            }
        }
        return false;
    }
}
