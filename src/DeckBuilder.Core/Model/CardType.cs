namespace DeckBuilder.Core.Model;

[Flags]
public enum CardType
{
    None = 0,
    Creature = 1,
    Land = 2,
    Instant = 4,
    Sorcery = 8,
    Artifact = 16,
    Enchantment = 32,
    Planeswalker = 64,
    Battle = 128,
    Kindred = 256,
    Legendary = 512,
    Basic = 1024,
    Snow = 2048,
    /// <summary>Transform, modal double-faced or reversible cards: an image exists for the back face.</summary>
    HasBackFace = 4096,
    /// <summary>Changeling: counts as every creature type for subtype selectors.</summary>
    Changeling = 8192,
}

public enum Layout
{
    Normal = 0,
    Split = 1,
    Flip = 2,
    Transform = 3,
    ModalDfc = 4,
    Meld = 5,
    Leveler = 6,
    Class = 7,
    Saga = 8,
    Adventure = 9,
    Mutate = 10,
    Prototype = 11,
    Battle = 12,
    Case = 13,
    Prepare = 14,
    ReversibleCard = 15,
    Other = 99,
}

public enum Rarity
{
    Common = 0,
    Uncommon = 1,
    Rare = 2,
    Mythic = 3,
    Special = 4,
    Bonus = 5,
}

public static class TypeLineParser
{
    private const char EmDash = '—';

    /// <summary>Parses the supertypes and card types of the first face of a type line.</summary>
    public static CardType ParseTypes(string? typeLine)
    {
        if (string.IsNullOrEmpty(typeLine)) return CardType.None;
        var left = SplitLeft(typeLine);
        var result = CardType.None;
        foreach (var token in left.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            result |= token switch
            {
                "Creature" => CardType.Creature,
                "Land" => CardType.Land,
                "Instant" => CardType.Instant,
                "Sorcery" => CardType.Sorcery,
                "Artifact" => CardType.Artifact,
                "Enchantment" => CardType.Enchantment,
                "Planeswalker" => CardType.Planeswalker,
                "Battle" => CardType.Battle,
                "Kindred" => CardType.Kindred,
                "Tribal" => CardType.Kindred,
                "Legendary" => CardType.Legendary,
                "Basic" => CardType.Basic,
                "Snow" => CardType.Snow,
                _ => CardType.None,
            };
        }
        return result;
    }

    /// <summary>Subtypes of one or more faces ("A // B" type lines are unioned), in original casing.</summary>
    public static string[] ParseSubtypes(string? typeLine)
    {
        if (string.IsNullOrEmpty(typeLine)) return [];
        var result = new List<string>();
        foreach (var face in typeLine.Split("//", StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = face.IndexOf(EmDash);
            if (idx < 0) continue;
            foreach (var token in face[(idx + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (!result.Contains(token, StringComparer.Ordinal)) result.Add(token);
        }
        return result.ToArray();
    }

    private static string SplitLeft(string typeLine)
    {
        var face = typeLine;
        var slash = face.IndexOf("//", StringComparison.Ordinal);
        if (slash >= 0) face = face[..slash];
        var idx = face.IndexOf(EmDash);
        return idx < 0 ? face : face[..idx];
    }
}
