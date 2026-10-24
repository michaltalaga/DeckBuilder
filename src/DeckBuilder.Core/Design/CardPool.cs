using System.Globalization;
using System.Text;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Design;

/// <summary>A card Claude may use, under its short id: the copies owned, the copies in the deck so far, and whether it must stay.</summary>
public sealed class PoolCard
{
    public required string Id { get; init; }
    public required Card Card { get; init; }
    public required int Owned { get; init; }
    public int InDeck { get; init; }
    /// <summary>The player chose it: it stays in the deck.</summary>
    public bool Pinned { get; init; }
    /// <summary>Copies the rules allow in a deck: 4, or 1 for a card restricted in the format.</summary>
    public required int Limit { get; init; }
    /// <summary>The wildcard a crafted copy takes, when crafting is on and the budget has wildcards of it; null otherwise.</summary>
    public Rarity? CraftRarity { get; init; }

    /// <summary>Owned copies the deck does not play yet, within the limit.</summary>
    public int Spare => Math.Max(0, Math.Min(Owned, Limit) - InDeck);
}

/// <summary>
/// The cards one question shows Claude, each under a short id (c1, c2, …) that is the only way Claude can name a card: the deck so far,
/// then the player's other cards that may join it, then cards to craft. No tags and no search: every card in reach goes in with its
/// full rules text, and Claude reads them.
/// </summary>
public sealed class CardPool
{
    private readonly Dictionary<string, PoolCard> _byId;
    private readonly Dictionary<int, PoolCard> _byCard;

    private CardPool(List<PoolCard> cards)
    {
        Cards = cards;
        _byId = cards.ToDictionary(c => c.Id, StringComparer.Ordinal);
        _byCard = cards.ToDictionary(c => c.Card.Id);
    }

    public IReadOnlyList<PoolCard> Cards { get; }

    public IReadOnlyList<string> Ids => Cards.Select(c => c.Id).ToList();

    public PoolCard? Get(string? id) => id is not null && _byId.TryGetValue(id, out var c) ? c : null;

    public PoolCard? Of(Card card) => _byCard.GetValueOrDefault(card.Id);

    /// <summary>The card with this name, in any case; null when the pool has none.</summary>
    public PoolCard? Named(string name) => Cards.FirstOrDefault(c => string.Equals(c.Card.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The deck's cards first (whatever they are, basic lands too), then, unless not <paramref name="others"/>, owned cards that may join
    /// it: no basic lands, legal in the format, within <paramref name="colors"/> (any color when null), on MTG Arena when the format is one
    /// of Arena's, nonbasic lands only when <paramref name="lands"/>; then <paramref name="crafts"/>, cards offered for crafting. With a
    /// <paramref name="budget"/>, every card on MTG Arena whose rarity it has wildcards for can be crafted.
    /// </summary>
    public static CardPool Build(CardIndex index, Collection collection, Format? format, Color? colors, IReadOnlyList<(Card Card, int Copies)>? deck = null,
        IEnumerable<string>? pinned = null, IEnumerable<Card>? crafts = null, bool lands = true, WildcardBudget? budget = null, bool others = true)
    {
        var owned = new Dictionary<int, int>(collection.Cards.Count);
        foreach (var o in collection.Cards) owned[o.Card.Id] = o.Quantity;
        var pins = pinned?.ToHashSet(StringComparer.Ordinal) ?? [];
        var inDeck = new Dictionary<int, int>();
        var order = new List<Card>();
        foreach (var (card, copies) in deck ?? [])
        {
            if (copies <= 0) continue;
            if (inDeck.TryAdd(card.Id, copies)) order.Add(card);
            else inDeck[card.Id] += copies;
        }

        bool Fits(Card card) => !card.IsBasicLand && (format is not { } f || card.IsLegal(f)) && (colors is not { } c || Colors.IsSubsetOf(card.Identity, c))
            && (!ArenaOnly(index, format) || card.OnArena);
        var rest = collection.Cards.Select(o => o.Card).Where(c => others && !inDeck.ContainsKey(c.Id) && Fits(c) && (lands || !c.IsLand)).OrderBy(c => c.IsLand).ThenBy(c => c, ReadingOrder).ToList();
        var craftOnly = (crafts ?? []).Where(c => !inDeck.ContainsKey(c.Id) && !owned.ContainsKey(c.Id) && Fits(c)).DistinctBy(c => c.Id).OrderBy(c => c.IsLand).ThenBy(c => c, ReadingOrder).ToList();

        var cards = new List<PoolCard>();
        foreach (var card in order.Concat(rest).Concat(craftOnly))
        {
            var limit = card.IsBasicLand ? DeckChecks.DeckSize : format is { } rf && card.IsRestricted(rf) ? 1 : 4;
            var rarity = WildcardBudget.RarityOf(card);
            var craftable = budget is { } b && !card.IsBasicLand && b.For(rarity) > 0 && (card.OnArena || !index.HasArena);
            cards.Add(new PoolCard
            {
                Id = "c" + (cards.Count + 1).ToString(CultureInfo.InvariantCulture),
                Card = card,
                Owned = owned.GetValueOrDefault(card.Id),
                InDeck = inDeck.GetValueOrDefault(card.Id),
                Pinned = pins.Contains(card.Name),
                Limit = limit,
                CraftRarity = craftable ? rarity : null,
            });
        }
        return new CardPool(cards);
    }

    /// <summary>Standard, Historic and Timeless are played on MTG Arena: a card that is not there cannot be in the deck.</summary>
    public static bool ArenaOnly(CardIndex index, Format? format)
        => index.HasArena && format is Format.Standard or Format.Historic or Format.Timeless;

    /// <summary>Colors grouped as a player sorts them (each color, then multicolor, then colorless), cheapest first within each.</summary>
    public static readonly IComparer<Card> ReadingOrder = Comparer<Card>.Create((a, b) =>
    {
        static int Group(Card c) => Colors.Count(c.Identity) switch { 0 => 6, 1 => Colors.IndexOf(c.Identity), _ => 5 };
        var x = Group(a).CompareTo(Group(b));
        if (x != 0) return x;
        x = string.CompareOrdinal(Colors.ToCode(a.Identity), Colors.ToCode(b.Identity));
        if (x != 0) return x;
        x = a.EffectiveMv.CompareTo(b.EffectiveMv);
        return x != 0 ? x : string.CompareOrdinal(a.Name, b.Name);
    });

    /// <summary>
    /// One card as Claude reads it: "c12 · 2 in deck, 3 owned · Name {2}{B} · Creature — Zombie · 2/2" and its rules text on the next line.
    /// </summary>
    public static void Write(StringBuilder sb, PoolCard c, CardTexts texts)
    {
        sb.Append(c.Id).Append(" · ");
        if (c.InDeck > 0) sb.Append(c.InDeck).Append(c.Pinned ? " in deck, pinned, " : " in deck, ");
        sb.Append(c.Owned).Append(" owned");
        if (c.CraftRarity is { } rarity) sb.Append(", craft ").Append(rarity.ToString().ToLowerInvariant());
        if (c.Limit == 1) sb.Append(", restricted to 1");
        sb.Append(" · ");
        AppendCard(sb, c.Card, texts);
    }

    /// <summary>"Name {cost} · type · P/T" and the rules text on the next line.</summary>
    public static void AppendCard(StringBuilder sb, Card card, CardTexts texts)
    {
        sb.Append(card.Name);
        if (card.ManaCostText.Length > 0) sb.Append(' ').Append(card.ManaCostText);
        sb.Append(" · ").Append(card.TypeLine);
        if (card.Power == -2 || card.Toughness == -2) sb.Append(" · */*");
        else if (card.Power >= 0) sb.Append(" · ").Append(card.Power).Append('/').Append(card.Toughness);
        sb.Append('\n');
        var text = texts.Get(card.Id).Replace("\n", " / ", StringComparison.Ordinal);
        if (text.Length > 0) sb.Append("   Text: ").Append(text).Append('\n');
    }

    /// <summary>A rough count of the tokens the cards take in a question: about four characters a token.</summary>
    public static int Tokens(IEnumerable<Card> cards, CardTexts texts)
    {
        var sb = new StringBuilder();
        foreach (var card in cards) AppendCard(sb, card, texts);
        return sb.Length / 4;
    }
}
