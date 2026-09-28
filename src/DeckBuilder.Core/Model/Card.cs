namespace DeckBuilder.Core.Model;

[Flags]
public enum TagSource
{
    None = 0,
    Rule = 1,
    Tagger = 2,
}

/// <summary>One functional tag on a card, with the rule that produced it (0 when only the community tagger did).</summary>
public readonly record struct TagHit(int TagId, int RuleId, TagSource Sources);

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

/// <summary>One theme a card takes part in: as a member (a Cat for Cats) or as a payoff (a card that rewards Cats).</summary>
public readonly record struct ThemeLink(int Theme, bool Payoff);

/// <summary>Absolute roles derived from tags and stats; independent of any archetype.</summary>
[Flags]
public enum Role
{
    None = 0,
    Land = 1,
    ManaFixing = 2,
    Removal = 4,
    CheapCreature = 8,
    Finisher = 16,
    CheapInteraction = 32,
}

/// <summary>An oracle-level card as loaded from the static index.</summary>
public sealed class Card
{
    private string[]? _subtypes;
    private ManaCost? _cost;

    public required int Id { get; init; }
    public required string Name { get; init; }
    public required string ManaCostText { get; init; }
    /// <summary>Parsed on first use: only the owned cards ever need it.</summary>
    public ManaCost Cost => _cost ??= ManaCost.Parse(ManaCostText);
    public required int Cmc { get; init; }
    /// <summary>Mana value used for curve and cost-capped selectors: cheapest half of a split card, creature half of an adventure, front face otherwise.</summary>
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
    public required TagHit[] Tags { get; init; }

    /// <summary>Strength in 60-card constructed, 0-10, from config/card-ratings.jsonl; -1 when the card is not rated.</summary>
    public int Rating { get; init; } = -1;

    /// <summary>How good the card is in each rated plan's deck, 0-10, by fit column (-1 unrated); empty when the card is not rated.</summary>
    public int[] Fit { get; init; } = [];

    public bool IsRated => Rating >= 0;

    /// <summary>Rated fit in the given fit column (an archetype's <c>FitColumn</c>), or -1.</summary>
    public int FitFor(int column) => column >= 0 && column < Fit.Length ? Fit[column] : -1;

    public Role Roles { get; internal set; }

    /// <summary>The themes the card takes part in, by theme number in <c>CardIndex.Themes</c>; set when the index loads.</summary>
    public ThemeLink[] ThemeLinks { get; internal set; } = [];

    /// <summary>Scryfall id of the canonical printing (images, export); empty until printing ids are loaded.</summary>
    public string CanonicalPrintingId { get; internal set; } = "";

    public bool IsLand => (Types & CardType.Land) != 0;
    public bool IsCreature => (Types & CardType.Creature) != 0;
    public bool IsBasicLand => (Types & (CardType.Basic | CardType.Land)) == (CardType.Basic | CardType.Land);
    public bool HasBackFace => (Types & CardType.HasBackFace) != 0;
    public bool IsChangeling => (Types & CardType.Changeling) != 0;

    public string[] Subtypes => _subtypes ??= TypeLineParser.ParseSubtypes(TypeLine);

    public bool HasTag(int tagId)
    {
        foreach (var t in Tags) if (t.TagId == tagId) return true;
        return false;
    }

    public TagHit? GetTag(int tagId)
    {
        foreach (var t in Tags) if (t.TagId == tagId) return t;
        return null;
    }

    public bool HasSubtype(string subtype)
    {
        if (IsChangeling && IsCreature) return true;
        foreach (var s in Subtypes)
            if (string.Equals(s, subtype, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public bool IsLegal(Format format) => (LegalityMask & Formats.LegalBit(format)) != 0;

    public bool IsRestricted(Format format) => (LegalityMask & Formats.RestrictedBit(format)) != 0;

    /// <summary>Popularity sort key: ranked cards first by rank, unranked last.</summary>
    public int PopularityKey => EdhrecRank == 0 ? int.MaxValue : EdhrecRank;

    public override string ToString() => Name;
}
