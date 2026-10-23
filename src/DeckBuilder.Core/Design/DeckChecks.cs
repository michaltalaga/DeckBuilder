using System.Globalization;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Design;

public enum CheckKind
{
    /// <summary>The deck does not have 60 cards; Value is its size.</summary>
    Size = 0,
    /// <summary>More copies of Card than the rules allow (Target).</summary>
    Copies = 1,
    /// <summary>More copies of Card (Value) than the player owns (Target), with no wildcards to craft the rest.</summary>
    NotOwned = 2,
    /// <summary>Crafting takes Value wildcards of Rarity, the budget has Target.</summary>
    Budget = 3,
    /// <summary>Card is not legal in the format.</summary>
    NotLegal = 4,
    /// <summary>Card is outside the deck's colors.</summary>
    OffColor = 5,
    /// <summary>Value lands where the curve wants about Target.</summary>
    Lands = 6,
    /// <summary>Value sources of Color where Card (the most demanding) wants Target.</summary>
    Sources = 7,
    /// <summary>No spell costs two.</summary>
    NoTwoDrops = 8,
    /// <summary>Value spell copies cost 5 or more, more than Target for the deck's pace.</summary>
    TopHeavy = 9,
    /// <summary>Value copies of interaction, fewer than Target for the deck's pace.</summary>
    Interaction = 10,
    /// <summary>Value copies of plays for turns 1-2, fewer than Target for the deck's pace.</summary>
    EarlyPlays = 11,
    /// <summary>Value land copies enter tapped, more than Target for the deck's pace.</summary>
    TappedLands = 12,
}

/// <summary>A problem the app's checks found in a deck list.</summary>
public sealed record DeckCheck(CheckKind Kind, string Card = "", int Value = 0, int Target = 0, Color Color = Color.None, Rarity Rarity = Rarity.Common);

/// <summary>The numbers of a deck list: its size, curve, mana sources and the copies in the roles that matter for the checks.</summary>
public sealed class DeckStats
{
    public required int Cards { get; init; }
    public required int Lands { get; init; }
    /// <summary>Spell copies by mana value 0, 1, 2, 3, 4, 5+ (X counted as 3 at least).</summary>
    public required int[] Curve { get; init; }
    public required double AverageMv { get; init; }
    /// <summary>Lands making each color, in WUBRG order.</summary>
    public required int[] Sources { get; init; }
    public required int Interaction { get; init; }
    public required int Early { get; init; }
}

/// <summary>
/// What the app checks in a deck before it counts: the rules (60 cards, copies owned or crafted within the wildcards, at most 4 of a
/// card, legal in the format, in the deck's colors) and what a working deck needs (lands for its curve, colored sources for its pips,
/// a two-drop, not too many expensive cards, enough interaction and early plays for its pace, by the roles Claude gave its cards).
/// </summary>
public static class DeckChecks
{
    public const int DeckSize = 60;
    public const int Buckets = 6;
    /// <summary>The curve bucket of a spell: its mana value (X spells at least <see cref="ManaBaseBuilder.XSpellMv"/>), 5 and more together.</summary>
    public static int Bucket(Card card) => Math.Clamp(CurveMv(card), 0, Buckets - 1);

    public static int CurveMv(Card card) => ManaBaseBuilder.CurveMv(card);

    /// <summary>The land count a curve wants: 17 plus 2.2 per point of average mana value, between 20 and 26.</summary>
    public static int LandsFor(double averageMv) => Math.Clamp((int)Math.Round(17 + 2.2 * averageMv, MidpointRounding.AwayFromZero), 20, 26);

    /// <param name="produces">The colors a land gives the deck (its mana, and the basics it fetches); its listed mana when null.</param>
    public static DeckStats Stats(IReadOnlyList<(Card Card, int Copies)> list, Func<Card, IReadOnlyList<string>> roles, Func<Card, Color>? produces = null)
    {
        produces ??= card => card.Produced;
        var curve = new int[Buckets];
        var sources = new int[5];
        var mvSum = 0.0;
        int spells = 0, lands = 0, interaction = 0, early = 0;
        foreach (var (card, copies) in list)
        {
            if (card.IsLand)
            {
                lands += copies;
                for (var i = 0; i < 5; i++)
                    if ((produces(card) & Colors.Wubrg[i]) != 0) sources[i] += copies;
                continue;
            }
            spells += copies;
            curve[Bucket(card)] += copies;
            mvSum += copies * CurveMv(card);
            var r = roles(card);
            if (r.Contains(Roles.Interaction)) interaction += copies;
            if (r.Contains(Roles.Early)) early += copies;
        }
        return new DeckStats
        {
            Cards = spells + lands,
            Lands = lands,
            Curve = curve,
            AverageMv = spells == 0 ? 0 : Math.Round(mvSum / spells, 2),
            Sources = sources,
            Interaction = interaction,
            Early = early,
        };
    }

    /// <summary>
    /// Everything wrong with <paramref name="list"/> (spells, nonbasic lands and basics) for a deck in <paramref name="colors"/>.
    /// <paramref name="owned"/> gives the copies the player has; copies beyond them must be crafted within <paramref name="budget"/>
    /// (cards not on MTG Arena cannot be). The role checks run only when <paramref name="pace"/> is known.
    /// </summary>
    public static List<DeckCheck> Run(IReadOnlyList<(Card Card, int Copies)> list, Color colors, Format? format, Func<Card, int> owned, WildcardBudget budget,
        Func<Card, IReadOnlyList<string>> roles, string? pace, bool arenaKnown = true, Func<Card, bool>? entersTapped = null, Func<Card, Color>? produces = null)
    {
        var checks = new List<DeckCheck>();
        var stats = Stats(list, roles, produces);
        if (stats.Cards != DeckSize) checks.Add(new DeckCheck(CheckKind.Size, Value: stats.Cards, Target: DeckSize));

        var crafts = new int[4];
        foreach (var (card, copies) in list)
        {
            if (card.IsBasicLand) continue;
            var limit = format is { } rf && card.IsRestricted(rf) ? 1 : 4;
            if (copies > limit) checks.Add(new DeckCheck(CheckKind.Copies, card.Name, copies, limit));
            if (format is { } f && !card.IsLegal(f)) checks.Add(new DeckCheck(CheckKind.NotLegal, card.Name));
            if (!Colors.IsSubsetOf(card.Identity, colors)) checks.Add(new DeckCheck(CheckKind.OffColor, card.Name));
            var missing = Math.Min(copies, limit) - owned(card);
            if (missing <= 0) continue;
            if (budget.Total == 0 || (arenaKnown && !card.OnArena)) checks.Add(new DeckCheck(CheckKind.NotOwned, card.Name, copies, owned(card)));
            else crafts[(int)WildcardBudget.RarityOf(card)] += missing;
        }
        for (var r = 0; r < 4; r++)
            if (crafts[r] > budget.For((Rarity)r)) checks.Add(new DeckCheck(CheckKind.Budget, Value: crafts[r], Target: budget.For((Rarity)r), Rarity: (Rarity)r));

        var wanted = LandsFor(stats.AverageMv);
        if (stats.Lands < wanted - 3 || stats.Lands > wanted + 3) checks.Add(new DeckCheck(CheckKind.Lands, Value: stats.Lands, Target: wanted));
        checks.AddRange(SourceChecks(list, colors, stats));

        var spells = list.Where(x => !x.Card.IsLand).ToList();
        if (spells.Count > 0 && stats.Curve[2] == 0) checks.Add(new DeckCheck(CheckKind.NoTwoDrops));
        if (pace is null || spells.Count == 0) return checks;
        var (early, interaction, topEnd, tapped) = Needs(pace);
        var expensive = stats.Curve[Buckets - 1];
        if (expensive > topEnd) checks.Add(new DeckCheck(CheckKind.TopHeavy, Value: expensive, Target: topEnd));
        if (stats.Interaction < interaction) checks.Add(new DeckCheck(CheckKind.Interaction, Value: stats.Interaction, Target: interaction));
        if (stats.Early < early) checks.Add(new DeckCheck(CheckKind.EarlyPlays, Value: stats.Early, Target: early));
        var slow = entersTapped is null ? 0 : list.Where(x => x.Card.IsLand && entersTapped(x.Card)).Sum(x => x.Copies);
        if (slow > tapped) checks.Add(new DeckCheck(CheckKind.TappedLands, Value: slow, Target: tapped));
        return checks;
    }

    /// <summary>Rules of thumb by pace: copies of early plays and of interaction a deck wants at least, of 5+ mana spells and of lands entering tapped at most.</summary>
    public static (int Early, int Interaction, int TopEnd, int Tapped) Needs(string pace) => pace switch
    {
        Paces.Aggro => (12, 4, 4, 4),
        Paces.Control => (4, 10, 10, 8),
        Paces.Combo => (6, 4, 8, 6),
        _ => (8, 6, 8, 6),
    };

    /// <summary>A color is short when its sources are fewer than its most demanding spell wants (<see cref="ManaBaseBuilder.WantedSources"/>).</summary>
    private static IEnumerable<DeckCheck> SourceChecks(IReadOnlyList<(Card Card, int Copies)> list, Color colors, DeckStats stats)
    {
        foreach (var color in Colors.Each(colors))
        {
            var i = Colors.IndexOf(color);
            Card? hardest = null;
            var want = 0;
            foreach (var (card, _) in list)
            {
                if (card.IsLand) continue;
                var pips = card.Cost.MonoPips[i];
                if (pips == 0) continue;
                var w = ManaBaseBuilder.WantedSources(pips, CurveMv(card));
                if (w > want || (w == want && hardest is not null && string.CompareOrdinal(card.Name, hardest.Name) < 0))
                {
                    want = w;
                    hardest = card;
                }
            }
            if (hardest is not null && stats.Sources[i] < want)
                yield return new DeckCheck(CheckKind.Sources, hardest.Name, stats.Sources[i], want, color);
        }
    }

    /// <summary>The check in words, for Claude (English) and for the player.</summary>
    public static string Describe(DeckCheck c, Language lang)
    {
        var pl = lang == Language.Pl;
        var color = ColorWord(c.Color, pl);
        var rarity = c.Rarity.ToString().ToLowerInvariant();
        return c.Kind switch
        {
            CheckKind.Size => pl ? $"Talia ma {c.Value} kart zamiast {DeckSize}." : $"The deck has {c.Value} cards instead of {DeckSize}.",
            CheckKind.Copies => pl ? $"{c.Card}: {c.Value} kopii, dozwolone {c.Target}." : $"{c.Card}: {c.Value} copies, the limit is {c.Target}.",
            CheckKind.NotOwned => pl ? $"{c.Card}: {c.Value} kopii, masz {c.Target}." : $"{c.Card}: {c.Value} copies, the player owns {c.Target}.",
            CheckKind.Budget => pl ? $"Do stworzenia potrzeba {c.Value} dzikich kart ({RarityWord(c.Rarity, pl)}), budżet ma {c.Target}." : $"Crafting takes {c.Value} {rarity} wildcards; the budget has {c.Target}.",
            CheckKind.NotLegal => pl ? $"{c.Card} nie jest dozwolona w tym formacie." : $"{c.Card} is not legal in the format.",
            CheckKind.OffColor => pl ? $"{c.Card} jest poza kolorami talii." : $"{c.Card} is outside the deck's colors.",
            CheckKind.Lands => pl ? $"{c.Value} lądów; przy tej krzywej talia chce około {c.Target}." : $"{c.Value} lands; the curve wants about {c.Target}.",
            CheckKind.Sources => pl ? $"Źródła many ({color}): {c.Value}; {c.Card} potrzebuje co najmniej {c.Target}." : $"{c.Value} {color} sources; {c.Card} wants at least {c.Target}.",
            CheckKind.NoTwoDrops => pl ? "Żaden czar nie kosztuje dwóch many." : "No spell costs two mana.",
            CheckKind.TopHeavy => pl ? $"{c.Value} kart kosztuje 5 lub więcej many; przy tym tempie zwykle najwyżej {c.Target}." : $"{c.Value} spells cost 5 or more mana; at this pace, usually at most {c.Target}.",
            CheckKind.Interaction => pl ? $"Interakcja: {c.Value} kart; przy tym tempie zwykle co najmniej {c.Target}." : $"{c.Value} copies of interaction; at this pace, usually at least {c.Target}.",
            CheckKind.EarlyPlays => pl ? $"Zagrania na tury 1-2: {c.Value} kart; przy tym tempie zwykle co najmniej {c.Target}." : $"{c.Value} plays for turns 1-2; at this pace, usually at least {c.Target}.",
            CheckKind.TappedLands => pl ? $"{c.Value} lądów wchodzi tapniętych; przy tym tempie zwykle najwyżej {c.Target}." : $"{c.Value} lands enter tapped; at this pace, usually at most {c.Target}.",
            _ => c.Kind.ToString(),
        };
    }

    private static string ColorWord(Color c, bool pl) => (c, pl) switch
    {
        (Color.W, true) => "białe",
        (Color.U, true) => "niebieskie",
        (Color.B, true) => "czarne",
        (Color.R, true) => "czerwone",
        (Color.G, true) => "zielone",
        (Color.W, _) => "white",
        (Color.U, _) => "blue",
        (Color.B, _) => "black",
        (Color.R, _) => "red",
        (Color.G, _) => "green",
        _ => "",
    };

    private static string RarityWord(Rarity r, bool pl) => (r, pl) switch
    {
        (Model.Rarity.Common, true) => "pospolite",
        (Model.Rarity.Uncommon, true) => "niepospolite",
        (Model.Rarity.Rare, true) => "rzadkie",
        (_, true) => "mityczne",
        _ => r.ToString().ToLowerInvariant(),
    };

    public static string Number(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
}
