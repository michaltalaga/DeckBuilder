using System.Globalization;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Design;

/// <summary>Wildcards the player is willing to spend on cards they do not own, by MTG Arena rarity.</summary>
public sealed record WildcardBudget(int Common, int Uncommon, int Rare, int Mythic)
{
    public static readonly WildcardBudget None = new(0, 0, 0, 0);

    public int For(Rarity rarity) => rarity switch
    {
        Rarity.Common => Common,
        Rarity.Uncommon => Uncommon,
        Rarity.Rare => Rare,
        _ => Mythic,
    };

    public int Total => Common + Uncommon + Rare + Mythic;

    /// <summary>What is left after crafting <paramref name="copies"/> copies of <paramref name="rarity"/>.</summary>
    public WildcardBudget Spend(Rarity rarity, int copies) => rarity switch
    {
        Rarity.Common => this with { Common = Common - copies },
        Rarity.Uncommon => this with { Uncommon = Uncommon - copies },
        Rarity.Rare => this with { Rare = Rare - copies },
        _ => this with { Mythic = Mythic - copies },
    };

    /// <summary>"common,uncommon,rare,mythic", e.g. "8,4,2,0"; missing or unreadable numbers are 0.</summary>
    public static WildcardBudget Parse(string? text)
    {
        var n = (text ?? "").Split(',').Select(x => int.TryParse(x.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? Math.Max(0, v) : 0)
            .Concat([0, 0, 0, 0]).Take(4).ToArray();
        return new WildcardBudget(n[0], n[1], n[2], n[3]);
    }

    /// <summary>The wildcard crafting a copy takes: the lowest rarity of the card's MTG Arena printings; special printings count as mythic.</summary>
    public static Rarity RarityOf(Card card)
    {
        var rarity = card.ArenaRarity ?? card.Rarity;
        return rarity > Rarity.Mythic ? Rarity.Mythic : rarity;
    }

    public override string ToString()
        => Total == 0 ? "none" : $"{Common} common, {Uncommon} uncommon, {Rare} rare, {Mythic} mythic";
}

/// <summary>
/// What the player asks for: a deck in their own words ("UB control", "built around Sheoldred", "no counterspells"), for a format,
/// in colors they may fix, with wildcards they may spend on cards they do not own. Whatever is left open, Claude decides.
/// </summary>
public sealed record DeckRequest
{
    public string Text { get; init; } = "";
    public Format? Format { get; init; }
    /// <summary>The deck's colors; null when Claude chooses them.</summary>
    public Color? Colors { get; init; }
    public WildcardBudget Budget { get; init; } = WildcardBudget.None;
    /// <summary>The language of the plan and the reasons; card names stay in English.</summary>
    public Language Language { get; init; } = Language.En;
}

/// <summary>
/// A deck to go on with: its cards (lands too), the ones the player pinned (they stay), the plan written for it (null for a deck
/// started by hand) and the colors picked on top of the cards' own.
/// </summary>
public sealed record DeckSoFar
{
    public required IReadOnlyList<(Card Card, int Copies)> Cards { get; init; }
    public IReadOnlyCollection<string> Pinned { get; init; } = [];
    public DeckPlan? Plan { get; init; }
    public Color Colors { get; init; }
    /// <summary>Most card copies the suggestions bring in.</summary>
    public int MaxCopies { get; init; } = 60;
}

/// <summary>A question Claude could not answer usefully, or one that cannot be asked (no cards fit the request); the message says why.</summary>
public sealed class DesignException(string message) : Exception(message);
