namespace DeckBuilder.Core.Model;

public sealed class CardFace
{
    private ManaCost? _cost;
    private CardType? _types;

    public CardFace(string name, string manaCost, string typeLine)
    {
        Name = name;
        ManaCostText = manaCost;
        TypeLine = typeLine;
    }

    public string Name { get; }
    public string ManaCostText { get; }
    public string TypeLine { get; }
    public ManaCost Cost => _cost ??= ManaCost.Parse(ManaCostText);
    public CardType Types => _types ??= TypeLineParser.ParseTypes(TypeLine);
}

/// <summary>An oracle-level card as loaded from the static index.</summary>
public sealed class Card
{
    private ManaCost? _cost;

    public required int Id { get; init; }
    public required string Name { get; init; }
    public required string ManaCostText { get; init; }
    /// <summary>Parsed on first use: only the owned cards ever need it.</summary>
    public ManaCost Cost => _cost ??= ManaCost.Parse(ManaCostText);
    public required int Cmc { get; init; }
    /// <summary>Mana value used for the curve: cheapest half of a split card, creature half of an adventure, front face otherwise.</summary>
    public required int EffectiveMv { get; init; }
    public required CardType Types { get; init; }
    public required string TypeLine { get; init; }
    public required Color Colors { get; init; }
    public required Color Identity { get; init; }
    public required Color Produced { get; init; }
    public required int LegalityMask { get; init; }
    public required Rarity Rarity { get; init; }
    /// <summary>The lowest rarity of the card's MTG Arena printings (what crafting it costs in wildcards); null when it is not on Arena or the index predates this.</summary>
    public Rarity? ArenaRarity { get; init; }
    public bool OnArena => ArenaRarity is not null;
    /// <summary>-1 when not a creature, -2 for "*".</summary>
    public required int Power { get; init; }
    public required int Toughness { get; init; }
    /// <summary>EDHREC rank, 0 when unranked (treated as least popular).</summary>
    public required int EdhrecRank { get; init; }
    public required string Set { get; init; }
    public required string CollectorNumber { get; init; }
    public required Layout Layout { get; init; }
    public required CardFace[] Faces { get; init; }

    /// <summary>Scryfall id of the canonical printing (images, export); empty until printing ids are loaded.</summary>
    public string CanonicalPrintingId { get; internal set; } = "";

    public bool IsLand => (Types & CardType.Land) != 0;
    public bool IsCreature => (Types & CardType.Creature) != 0;
    public bool IsBasicLand => (Types & (CardType.Basic | CardType.Land)) == (CardType.Basic | CardType.Land);
    public bool HasBackFace => (Types & CardType.HasBackFace) != 0;

    public bool IsLegal(Format format) => (LegalityMask & Formats.LegalBit(format)) != 0;

    public bool IsRestricted(Format format) => (LegalityMask & Formats.RestrictedBit(format)) != 0;

    /// <summary>Popularity sort key: ranked cards first by rank, unranked last.</summary>
    public int PopularityKey => EdhrecRank == 0 ? int.MaxValue : EdhrecRank;

    public override string ToString() => Name;
}
