using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Design;

/// <summary>Cards Claude names by name rather than by id, and the checks one goes through before it counts.</summary>
public static class NamedCards
{
    /// <summary>The card with exactly this name, else the card or face with this name in any case and punctuation.</summary>
    public static Card? Find(CardIndex index, string name)
    {
        var key = NameKey.Normalize(name);
        var byName = index.FindByName(key);
        return byName.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.Ordinal)) ?? byName.FirstOrDefault() ?? index.FindByFaceName(key).FirstOrDefault();
    }

    /// <summary>
    /// The named card when it may be crafted into a deck: it exists, is no basic land, is on MTG Arena, is legal in the format, is within
    /// <paramref name="colors"/> (none: any), and the budget has wildcards of its rarity; otherwise null and why not, in English.
    /// </summary>
    public static (Card? Card, string Why) Check(CardIndex index, string name, Format? format, Color colors, WildcardBudget budget)
    {
        var card = Find(index, name);
        if (card is null) return (null, "no card has this name");
        if (card.IsBasicLand) return (null, "a basic land");
        if (index.HasArena && !card.OnArena) return (null, "not on MTG Arena");
        if (format is { } f && !card.IsLegal(f)) return (null, $"not legal in {Formats.Key(f)}");
        if (colors != Color.None && !Colors.IsSubsetOf(card.Identity, colors)) return (null, $"outside the deck's colors ({Colors.ToCode(card.Identity)})");
        var rarity = WildcardBudget.RarityOf(card);
        if (budget.For(rarity) <= 0) return (null, $"no {rarity.ToString().ToLowerInvariant()} wildcards to craft it");
        return (card, "");
    }
}
