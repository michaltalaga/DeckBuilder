using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Assembly;

/// <summary>The lands of a mana base: owned nonbasic lands, and basic lands by color.</summary>
public sealed record ManaBase(IReadOnlyList<(Card Card, int Copies)> Nonbasics, IReadOnlyDictionary<Color, int> Basics)
{
    public int Count => Nonbasics.Sum(x => x.Copies) + Basics.Values.Sum();
}

/// <summary>How a mana base is picked.</summary>
public sealed record ManaSettings
{
    public static readonly ManaSettings Default = new();

    /// <summary>Every color the spells use gets at least this many sources, taken from the color with the most.</summary>
    public int MinSourcesPerColor { get; init; } = 3;
    /// <summary>Nonbasic lands never fill the last N land slots, so basics keep colors honest.</summary>
    public int NonbasicReserve { get; init; } = 4;
    public double EnterTappedPenalty { get; init; } = 1.0;
    /// <summary>Most lands that always enter tapped.</summary>
    public int MaxTappedLands { get; init; } = 5;
}

/// <summary>Picks owned nonbasic lands and splits the remaining land slots into basics by colored pip counts.</summary>
public static class ManaBaseBuilder
{
    /// <summary>
    /// The lands for <paramref name="landCount"/> slots of a deck in <paramref name="colors"/>: owned lands making two or more of its
    /// colors (the most colors first, few that enter tapped, never the last <see cref="ManaSettings.NonbasicReserve"/> slots), then basics
    /// split by the colored pips of <paramref name="spells"/> and moved, one at a time, to the colors short of the sources their most
    /// demanding spell wants (<see cref="WantedSources"/>), from the colors with the most to spare. Any number of colors.
    /// </summary>
    /// <param name="lands">Nonbasic lands the deck may play and how many copies of each (owned, at most 4).</param>
    /// <param name="inDeck">
    /// Lands the deck plays already (the player's, or the ones Claude picked): they count toward the cap on lands entering tapped and
    /// toward the sources of each color, so the basics added go to the colors still short.
    /// </param>
    /// <param name="produces">The colors a land gives the deck (its mana, and the basics it fetches); its listed mana when null.</param>
    public static ManaBase Build(Color colors, IReadOnlyList<(Card Card, int Copies)> spells, IEnumerable<(Card Card, int Copies)> lands, int landCount,
        Func<Card, bool> entersTapped, IReadOnlyList<(Card Card, int Copies)>? inDeck = null, Func<Card, Color>? produces = null, ManaSettings? settings = null)
    {
        settings ??= ManaSettings.Default;
        produces ??= card => card.Produced;
        var played = (inDeck ?? []).Where(x => x.Card.IsLand && x.Copies > 0).ToList();
        var colorCount = Colors.Count(colors);
        var scored = new List<(Card Card, int Copies, double Score, bool Tapped)>();
        foreach (var (card, copies) in lands)
        {
            if (!card.IsLand || card.IsBasicLand || copies <= 0 || !Colors.IsSubsetOf(card.Identity, colors)) continue;
            var produced = Colors.Count(produces(card) & colors);
            if (colorCount < 2 || produced < 2) continue;
            var tapped = entersTapped(card);
            scored.Add((card, copies, 2.0 * produced - (tapped ? settings.EnterTappedPenalty : 0), tapped));
        }

        // Tapped duals beat basics on colors but slow the deck down: past the cap, basics take the slot.
        var tappedCopies = played.Where(x => entersTapped(x.Card)).Sum(x => x.Copies);
        var nonbasics = new List<(Card Card, int Copies)>();
        var nonbasicCopies = 0;
        var limit = Math.Max(0, landCount - settings.NonbasicReserve);
        foreach (var (card, copies, _, tapped) in scored
                     .OrderByDescending(s => s.Score)
                     .ThenBy(s => s.Card.PopularityKey)
                     .ThenBy(s => s.Card.Name, StringComparer.Ordinal))
        {
            if (nonbasicCopies >= limit) break;
            var take = Math.Min(copies, limit - nonbasicCopies);
            if (tapped) take = Math.Min(take, settings.MaxTappedLands - tappedCopies);
            if (take <= 0) continue;
            if (tapped) tappedCopies += take;
            nonbasics.Add((card, take));
            nonbasicCopies += take;
        }

        var basicsTotal = Math.Max(0, landCount - nonbasicCopies);
        var pips = new double[5];
        foreach (var (card, copies) in spells)
            for (var i = 0; i < 5; i++) pips[i] += copies * card.Cost.PipWeights[i];
        var deckColors = Colors.Each(colors).ToArray();
        var pipSum = deckColors.Sum(c => pips[Colors.IndexOf(c)]);

        var basics = new Dictionary<Color, int>();
        if (deckColors.Length == 0)
        {
            // A colorless deck: any basic casts its spells; Wastes says so.
            if (basicsTotal > 0) basics[Color.None] = basicsTotal;
            return new ManaBase(nonbasics, basics);
        }
        var exact = new double[deckColors.Length];
        var counts = new int[deckColors.Length];
        var assigned = 0;
        for (var k = 0; k < deckColors.Length; k++)
        {
            var share = pipSum > 0 ? pips[Colors.IndexOf(deckColors[k])] / pipSum : 1.0 / deckColors.Length;
            exact[k] = basicsTotal * share;
            counts[k] = (int)Math.Floor(exact[k]);
            assigned += counts[k];
        }
        var order = Enumerable.Range(0, deckColors.Length).OrderByDescending(k => exact[k] - counts[k]).ThenBy(k => k).ToArray();
        for (var r = 0; r < basicsTotal - assigned; r++) counts[order[r % deckColors.Length]]++;

        // Targets: the sources each color's most demanding spell wants, and a few for any color the spells use at all. A color short of its
        // target takes a basic from the color with the most to spare, as long as that leaves them two or more apart; past what the lands
        // can do, the shortfall is shared rather than left to one color. The lands the deck plays already count as sources.
        var want = new int[deckColors.Length];
        var have = new int[deckColors.Length];
        for (var k = 0; k < deckColors.Length; k++)
        {
            var i = Colors.IndexOf(deckColors[k]);
            if (pips[i] > 0) want[k] = settings.MinSourcesPerColor;
            foreach (var (card, _) in spells)
                if (card.Cost.MonoPips[i] > 0) want[k] = Math.Max(want[k], WantedSources(card.Cost.MonoPips[i], CurveMv(card)));
            have[k] = counts[k] + nonbasics.Concat(played).Where(x => (produces(x.Card) & deckColors[k]) != 0).Sum(x => x.Copies);
        }
        for (var moves = 0; moves < 5 * Math.Max(1, basicsTotal); moves++)
        {
            var poor = Enumerable.Range(0, deckColors.Length).MaxBy(k => (want[k] - have[k], -k));
            var givers = Enumerable.Range(0, deckColors.Length).Where(k => counts[k] > 0).ToList();
            if (givers.Count == 0) break;
            var r = givers.MinBy(k => (want[k] - have[k], k));
            if (r == poor || want[poor] - have[poor] <= 0 || (want[poor] - have[poor]) - (want[r] - have[r]) < 2) break;
            counts[r]--;
            have[r]--;
            counts[poor]++;
            have[poor]++;
        }
        for (var k = 0; k < deckColors.Length; k++) basics[deckColors[k]] = counts[k];
        return new ManaBase(nonbasics, basics);
    }

    /// <summary>
    /// Sources of a color a 60-card deck wants for a spell with <paramref name="pips"/> pips of it and <paramref name="manaValue"/>: after
    /// Frank Karsten's numbers for casting it on curve, eased by four, as a deck need not always do that.
    /// </summary>
    public static int WantedSources(int pips, int manaValue)
    {
        // Karsten (60 cards, on curve): C 14/13/12/11/10/9 for mana value 1-6; CC 21/18/16/15/13 for 2-6; CCC 23/21/19/17 for 3-6; CCCC 24/22/20 for 4-6.
        int[] one = [14, 13, 12, 11, 10, 9];
        int[] two = [21, 18, 16, 15, 13];
        int[] three = [23, 21, 19, 17];
        int[] four = [24, 22, 20];
        var table = pips switch { 1 => one, 2 => two, 3 => three, _ => four };
        var first = Math.Min(pips, 4);
        return table[Math.Clamp(manaValue - first, 0, table.Length - 1)] - 4;
    }

    /// <summary>Mana value an X spell counts as on the curve, at least.</summary>
    public const int XSpellMv = 3;

    /// <summary>The mana value a spell counts as on the curve: X spells at least <see cref="XSpellMv"/>.</summary>
    public static int CurveMv(Card card) => card.Cost.HasX ? Math.Max(card.EffectiveMv, XSpellMv) : card.EffectiveMv;
}
