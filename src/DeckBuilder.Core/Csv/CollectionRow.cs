namespace DeckBuilder.Core.Csv;

public enum Finish
{
    Unknown = 0,
    Normal = 1,
    Foil = 2,
    Etched = 3,
}

/// <summary>One line of a collection export, before matching. Rows from an MTG Arena log carry the Arena card id (grpId) and no name.</summary>
public sealed record CollectionRow(
    int Line,
    string Name,
    int Quantity,
    string? SetCode,
    string? CollectorNumber,
    string? ScryfallId,
    Finish Finish,
    string? Language,
    int? ArenaId = null)
{
    public static Finish ParseFinish(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Finish.Unknown;
        var v = value.Trim().ToLowerInvariant();
        return v switch
        {
            "normal" or "nonfoil" or "non-foil" or "regular" or "false" or "no" => Finish.Normal,
            "foil" or "true" or "yes" => Finish.Foil,
            "etched" or "etched foil" => Finish.Etched,
            _ => Finish.Unknown,
        };
    }

    public static int ParseQuantity(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return 0;
        var v = value.Trim().TrimEnd('x', 'X');
        return int.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;
    }

    public static string? Clean(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
