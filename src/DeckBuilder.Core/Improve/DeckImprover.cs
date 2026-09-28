using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Workflow;

namespace DeckBuilder.Core.Improve;

/// <summary>Wildcards the player is willing to spend on the suggestions, by Arena rarity.</summary>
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
}

public enum SwapKind
{
    /// <summary>A spell that works with more of the deck than the copies it replaces.</summary>
    Synergy = 0,
    /// <summary>A land making two of the deck's colors, in place of basic lands.</summary>
    Mana = 1,
}

/// <summary>
/// One suggested addition: <see cref="Copies"/> copies of <see cref="Card"/>, <see cref="Craft"/> of them crafted with
/// <see cref="CraftRarity"/> wildcards, in place of <see cref="Cuts"/> (what the engine cuts for it: the copies working with the fewest
/// cards, keeping the deck's minimums). <see cref="Links"/> counts the other cards one copy works with afterwards, through
/// <see cref="LinkThemes"/>; <see cref="SynergyGain"/> is the deck's synergy change (0-100 scale, unrounded). A mana addition adds
/// <see cref="SourceGain"/> sources of the deck's colors.
/// </summary>
public sealed record Addition(
    string Id,
    SwapKind Kind,
    Card Card,
    int Copies,
    int Craft,
    Rarity CraftRarity,
    int Links,
    double SynergyGain,
    int SourceGain,
    bool Tapped)
{
    public IReadOnlyList<ThemeLinkCount> LinkThemes { get; init; } = [];
    public IReadOnlyList<(Card Card, int Copies)> Cuts { get; init; } = [];
}

public sealed class ImproveOptions
{
    public WildcardBudget Budget { get; init; } = WildcardBudget.None;
    /// <summary>Most card copies the suggestions may add (and so cut) in total.</summary>
    public int MaxChanges { get; init; } = 8;
    public int MaxSynergy { get; init; } = 30;
    public int MaxMana { get; init; } = 8;
    /// <summary>Cards of the whole pool tried as additions, the ones adding the most links first.</summary>
    public int CandidatePool { get; init; } = 80;
    /// <summary>Whether a chosen spell must add synergy (Improve); a deck built card by card also takes removal and card draw.</summary>
    public bool RequireGain { get; init; } = true;
    /// <summary>
    /// Rules text by card, when known: a land is then suggested only when a free mana ability names two of the deck's colors
    /// ("{T}: Add {R} or {W}"), not for "any color" under conditions.
    /// </summary>
    public Func<Card, string>? Text { get; init; }
}

/// <summary>The engine's suggestions for a deck: the menu of additions worth considering, and the ones it would make itself.</summary>
public sealed class Improvement
{
    /// <summary>Each addition as it could be made on its own, at the most copies budget and change limit allow.</summary>
    public required IReadOnlyList<Addition> Menu { get; init; }
    /// <summary>
    /// The engine's own choice within the budget and the change limit, in the order made: menu additions (same ids) as they fit
    /// together, some with fewer copies than on the menu.
    /// </summary>
    public required IReadOnlyList<Addition> Plan { get; init; }
}

/// <summary>A deck after additions: the new list, the additions as made and every copy cut for them.</summary>
public sealed class Resolution
{
    public required List<(Card Card, int Copies)> List { get; init; }
    public required IReadOnlyList<Addition> Added { get; init; }
    public required IReadOnlyList<(Card Card, int Copies)> Cuts { get; init; }
}

/// <summary>
/// Suggests additions to a deck from the whole card pool, owned or not: spells that work with more of the deck than the copies they
/// replace, and lands of two of its colors in place of basics. The engine decides the cuts (fewest links first, keeping the deck's
/// minimums) and computes every number exactly; which additions to make is left to its greedy plan, the player, or Claude.
/// </summary>
public sealed class DeckImprover
{
    private readonly CardIndex _index;
    private readonly EngineSettings _settings;
    private readonly Dictionary<int, Color> _basicColors = new();

    public DeckImprover(CardIndex index, EngineSettings settings)
    {
        _index = index;
        _settings = settings;
        foreach (var (color, card) in index.Basics) _basicColors[card.Id] = color;
    }

    /// <summary>The deck's cards as a list: spells, nonbasic lands, then basics.</summary>
    public static List<(Card Card, int Copies)> ListOf(Deck deck)
    {
        var list = new List<(Card, int)>();
        foreach (var e in deck.Spells) list.Add((e.Card, e.Copies));
        foreach (var e in deck.NonbasicLands) list.Add((e.Card, e.Copies));
        foreach (var color in Colors.Wubrg)
            if (deck.Basics.GetValueOrDefault(color) is > 0 and var n && deck.BasicCards.TryGetValue(color, out var basic)) list.Add((basic, n));
        return list;
    }

    /// <summary>The menu and the engine's plan; <paramref name="keep"/> are never cut.</summary>
    public Improvement Suggest(Deck deck, Collection collection, Format? format, ImproveOptions options, IEnumerable<Card>? keep = null)
    {
        var kept = keep?.ToList() ?? [];
        var start = new PlanState(this, deck, collection, format, options, kept);
        var synergy = SynergyMenu(start, deck, format, options);
        var mana = ManaMenu(start, deck, format, options);

        // The engine's own plan: the addition adding the most synergy per copy to the deck as changed so far, again and again;
        // then mana additions while budget and changes last.
        var plan = new PlanState(this, deck, collection, format, options, kept);
        var planned = new List<Addition>();
        var open = synergy.ToList();
        while (open.Count > 0)
        {
            Addition? best = null;
            var bestScore = 0.0;
            var bestAt = -1;
            for (var i = 0; i < open.Count; i++)
            {
                var tried = plan.Try(open[i]);
                if (tried is null || tried.SynergyGain <= 0) continue;
                var score = tried.SynergyGain / tried.Copies;
                if (best is null || score > bestScore + 1e-9 || (Math.Abs(score - bestScore) <= 1e-9 && Cheaper(tried, best)))
                {
                    best = tried;
                    bestScore = score;
                    bestAt = i;
                }
            }
            if (best is null) break;
            plan.Commit(best);
            planned.Add(best);
            open.RemoveAt(bestAt);
        }
        foreach (var a in mana)
        {
            var tried = plan.Try(a);
            if (tried is null) continue;
            plan.Commit(tried);
            planned.Add(tried);
        }

        return new Improvement { Menu = synergy.Concat(mana).ToList(), Plan = planned };
    }

    /// <summary>
    /// The additions of <paramref name="ordered"/> that can be made together, in that order: the budget and the change limit hold
    /// (an addition may shrink to fit) and a spell still adds synergy after the ones before it. <paramref name="keep"/> are never cut.
    /// </summary>
    public IReadOnlyList<Addition> Select(Deck deck, Collection collection, Format? format, IEnumerable<Addition> ordered, IEnumerable<Card> keep, ImproveOptions options)
    {
        var state = new PlanState(this, deck, collection, format, options, keep);
        var chosen = new List<Addition>();
        foreach (var a in ordered)
        {
            var tried = state.Try(a);
            if (tried is null || (options.RequireGain && tried.Kind == SwapKind.Synergy && tried.SynergyGain <= 0)) continue;
            state.Commit(tried);
            chosen.Add(tried);
        }
        return chosen;
    }

    /// <summary>
    /// Each addition on its own, for the deck as it is: as many copies as fit, up to the ones asked for, within the budget, with its cuts
    /// and numbers; null for one that cannot be made now (no room, no budget, nothing to cut). One is never made before another here, so
    /// each can be taken alone. <paramref name="keep"/> are never cut.
    /// </summary>
    public IReadOnlyList<Addition?> Each(Deck deck, Collection collection, Format? format, IEnumerable<Addition> additions, IEnumerable<Card> keep, ImproveOptions options)
    {
        var state = new PlanState(this, deck, collection, format, options, keep);
        return additions.Select(state.Try).ToList();
    }

    /// <summary>
    /// The deck with the given cards added, in order (spells cut the copies working with the fewest cards, lands cut basics), with no budget
    /// or change limit: the player chose them. <paramref name="keep"/> are never cut.
    /// </summary>
    public Resolution Resolve(Deck deck, Collection collection, Format? format, IEnumerable<(Card Card, int Copies)> additions, IEnumerable<Card> keep)
    {
        var options = new ImproveOptions { Budget = new WildcardBudget(999, 999, 999, 999), MaxChanges = 999 };
        var state = new PlanState(this, deck, collection, format, options, keep) { IgnoreTappedCap = true };
        var added = new List<Addition>();
        foreach (var (card, copies) in additions)
        {
            if (copies <= 0 || card.IsBasicLand) continue;
            var tried = state.Try(new Addition("", card.IsLand ? SwapKind.Mana : SwapKind.Synergy, card, copies, 0, Rarity.Common, 0, 0, 0, false));
            if (tried is null) continue;
            state.Commit(tried);
            added.Add(tried);
        }
        return new Resolution { List = state.ListIn(ListOf(deck)), Added = added, Cuts = state.Cuts() };
    }

    private List<Addition> SynergyMenu(PlanState state, Deck deck, Format? format, ImproveOptions options)
    {
        var unit = deck.Unit;
        var (members, payoffs) = state.Counts();

        // Additions worth trying: what one more copy of each card would link to, best first.
        var pool = new List<(Card Card, int Gain)>();
        foreach (var card in _index.Cards)
        {
            if (card.IsLand || card.ThemeLinks.Length == 0) continue;
            if (!Colors.IsSubsetOf(card.Identity, unit.Colors)) continue;
            if (format is { } f && !card.IsLegal(f)) continue;
            if (state.Room(card) <= 0) continue;
            var gain = LinksOf(card, state.SpellCopies(card), members, payoffs);
            if (gain > 0) pool.Add((card, gain));
        }
        var tries = pool
            .OrderByDescending(p => p.Gain)
            .ThenBy(p => state.CraftFor(p.Card, 1) > 0)
            .ThenBy(p => state.RarityOf(p.Card))
            .ThenBy(p => p.Card.PopularityKey)
            .ThenBy(p => p.Card.Name, StringComparer.Ordinal)
            .Take(options.CandidatePool)
            .ToList();

        var found = new List<Addition>();
        foreach (var (card, _) in tries)
        {
            var tried = state.Try(new Addition("", SwapKind.Synergy, card, int.MaxValue, 0, Rarity.Common, 0, 0, 0, false));
            if (tried is not null && tried.SynergyGain > 0) found.Add(tried);
        }
        return found
            .OrderByDescending(a => a.SynergyGain / a.Copies)
            .ThenBy(a => a.Craft > 0)
            .ThenBy(a => a.CraftRarity)
            .ThenBy(a => a.Card.PopularityKey)
            .ThenBy(a => a.Card.Name, StringComparer.Ordinal)
            .Take(options.MaxSynergy)
            .Select((a, i) => a with { Id = "s" + (i + 1) })
            .ToList();
    }

    private List<Addition> ManaMenu(PlanState state, Deck deck, Format? format, ImproveOptions options)
    {
        var unit = deck.Unit;
        if (unit.ColorCount < 2) return [];
        var found = new List<Addition>();
        foreach (var card in _index.Cards)
        {
            if (!card.IsLand || card.IsBasicLand) continue;
            if (Colors.Count(card.Produced & unit.Colors) < 2) continue;
            if (options.Text is { } text && Colors.Count(ManaText.NamedColors(text(card)) & unit.Colors) < 2) continue;
            if (!Colors.IsSubsetOf(card.Identity, unit.Colors)) continue;
            if (format is { } f && !card.IsLegal(f)) continue;
            var tried = state.Try(new Addition("", SwapKind.Mana, card, int.MaxValue, 0, Rarity.Common, 0, 0, 0, false));
            if (tried is not null) found.Add(tried);
        }
        return found
            .OrderBy(a => a.Tapped)
            .ThenBy(a => a.Craft > 0)
            .ThenByDescending(a => a.SourceGain)
            .ThenBy(a => a.CraftRarity)
            .ThenBy(a => a.Card.PopularityKey)
            .ThenBy(a => a.Card.Name, StringComparer.Ordinal)
            .Take(options.MaxMana)
            .Select((a, i) => a with { Id = "m" + (i + 1) })
            .ToList();
    }

    /// <summary>Owned copies first, then the cheaper wildcard, then the more popular card.</summary>
    private static bool Cheaper(Addition a, Addition b)
    {
        if ((a.Craft > 0) != (b.Craft > 0)) return a.Craft == 0;
        if (a.CraftRarity != b.CraftRarity) return a.CraftRarity < b.CraftRarity;
        return a.Card.PopularityKey < b.Card.PopularityKey;
    }

    /// <summary>
    /// Other cards one copy of <paramref name="card"/> works with, from theme counts that hold <paramref name="counted"/> copies of it:
    /// a card works with none of its own copies.
    /// </summary>
    private static int LinksOf(Card card, int counted, int[] members, int[] payoffs)
    {
        var links = 0;
        foreach (var l in card.ThemeLinks)
        {
            var others = l.Payoff ? members[l.Theme] : payoffs[l.Theme];
            if (card.ThemeLinks.Contains(new ThemeLink(l.Theme, !l.Payoff))) others -= counted;
            if (others > 0) links += others;
        }
        return links;
    }

    private double Synergy(long pairs, int copies)
    {
        if (copies == 0) return 0;
        var perCard = pairs / (double)copies;
        return 100 * perCard / (perCard + _settings.Assembly.SynergyHalf);
    }

    /// <summary>The deck as additions are made to it: its cards, the cuts so far, what is left of the budget and of the change limit.</summary>
    private sealed class PlanState
    {
        private readonly DeckImprover _owner;
        private readonly AnalysisUnit _unit;
        private readonly Format? _format;
        private readonly Dictionary<Card, int> _spells = new();
        private readonly Dictionary<Card, int> _lands = new();
        private readonly Dictionary<Color, int> _basics = new();
        private readonly Dictionary<int, int> _owned = new();
        private readonly HashSet<int> _protected = new();
        private readonly Dictionary<Card, int> _cut = new();
        private readonly Dictionary<int, int[]> _quotaMatches = new();
        private readonly int[] _budget;
        private readonly int _tappedTag;
        private readonly int _maxTapped;
        private int _changesLeft;
        /// <summary>Card slots a deck short of 60 still has: additions fill them before anything is cut.</summary>
        private int _free;
        private int _tapped;
        private long _pairs;
        private int _spellCopies;

        public PlanState(DeckImprover owner, Deck deck, Collection collection, Format? format, ImproveOptions options, IEnumerable<Card> keep)
        {
            _owner = owner;
            _unit = deck.Unit;
            _format = format;
            foreach (var e in deck.Spells) _spells[e.Card] = e.Copies;
            foreach (var e in deck.NonbasicLands) _lands[e.Card] = e.Copies;
            foreach (var (color, n) in deck.Basics) _basics[color] = n;
            foreach (var o in collection.Cards) _owned[o.Card.Id] = o.Quantity;
            foreach (var card in keep) _protected.Add(card.Id);
            var b = options.Budget;
            _budget = [b.Common, b.Uncommon, b.Rare, b.Mythic];
            _changesLeft = options.MaxChanges;
            _free = Math.Max(0, DeckAssembler.DeckSize - deck.TotalCards);
            owner._index.TryGetTagId(TagKeys.EntersTapped, out _tappedTag);
            var archetypeMax = deck.Unit.Archetype.Lands.MaxTapped;
            _maxTapped = archetypeMax >= 0 ? archetypeMax : owner._settings.Assembly.MaxTappedLands;
            _tapped = _lands.Where(kv => IsTapped(kv.Key)).Sum(kv => kv.Value);
            (_pairs, _spellCopies) = Measure(_spells);
        }

        /// <summary>Lands the player chose may go past the tapped-land cap.</summary>
        public bool IgnoreTappedCap { get; init; }

        public int SpellCopies(Card card) => _spells.GetValueOrDefault(card);

        public Rarity RarityOf(Card card)
        {
            var rarity = card.ArenaRarity ?? card.Rarity;
            return rarity > Rarity.Mythic ? Rarity.Mythic : rarity;
        }

        /// <summary>Copies of the card the rules still allow in the deck.</summary>
        public int Room(Card card)
        {
            var limit = _format is { } f && card.IsRestricted(f) ? 1 : 4;
            return limit - _spells.GetValueOrDefault(card) - _lands.GetValueOrDefault(card);
        }

        /// <summary>Copies to craft when <paramref name="adding"/> more come in: the ones beyond what the player owns and the deck does not already play.</summary>
        public int CraftFor(Card card, int adding)
        {
            var inDeck = _spells.GetValueOrDefault(card) + _lands.GetValueOrDefault(card);
            var owned = _owned.GetValueOrDefault(card.Id);
            return Math.Max(0, inDeck + adding - owned) - Math.Max(0, inDeck - owned);
        }

        public (int[] Members, int[] Payoffs) Counts() => Counts(_spells);

        private (int[] Members, int[] Payoffs) Counts(Dictionary<Card, int> spells)
        {
            var members = new int[_owner._index.Themes.Count];
            var payoffs = new int[members.Length];
            foreach (var (card, n) in spells)
                foreach (var l in card.ThemeLinks) (l.Payoff ? payoffs : members)[l.Theme] += n;
            return (members, payoffs);
        }

        /// <summary>
        /// The addition as it can be made now, with as many copies as possible up to the ones asked for, its cuts and its numbers for the
        /// deck as it is; null when it cannot be made (a card already cut, no room, no budget, nothing left of the change limit or to cut).
        /// </summary>
        public Addition? Try(Addition a)
        {
            var card = a.Card;
            if (_cut.ContainsKey(card)) return null;
            var k = Math.Min(Math.Min(a.Copies, Room(card)), _changesLeft);
            var tapped = a.Kind == SwapKind.Mana && IsTapped(card);
            if (tapped && !IgnoreTappedCap) k = Math.Min(k, _maxTapped - _tapped);
            var rarity = RarityOf(card);
            var onArena = !_owner._index.HasArena || card.OnArena;
            while (k > 0 && CraftFor(card, k) > (onArena ? _budget[(int)rarity] : 0)) k--;
            if (k <= 0) return null;

            if (a.Kind == SwapKind.Mana)
            {
                var cuts = BasicCuts(card, k);
                k = cuts.Sum(c => c.Copies);
                if (k == 0) return null;
                return a with
                {
                    Copies = k,
                    Craft = CraftFor(card, k),
                    CraftRarity = rarity,
                    SourceGain = k * (Colors.Count(card.Produced & _unit.Colors) - 1),
                    Tapped = tapped,
                    SynergyGain = 0,
                    Cuts = cuts,
                };
            }

            var after = new Dictionary<Card, int>(_spells);
            after[card] = after.GetValueOrDefault(card) + k;
            var needCuts = Math.Max(0, k - _free);
            var spellCuts = needCuts > 0 ? SpellCuts(after, card, needCuts) : [];
            if (spellCuts.Sum(c => c.Copies) < needCuts) return null;
            var (pairsAfter, copiesAfter) = Measure(after);
            var (members, payoffs) = Counts(after);
            var links = new List<ThemeLinkCount>();
            foreach (var l in card.ThemeLinks)
            {
                var others = l.Payoff ? members[l.Theme] : payoffs[l.Theme];
                if (card.ThemeLinks.Contains(new ThemeLink(l.Theme, !l.Payoff))) others -= after[card];
                if (others > 0) links.Add(new ThemeLinkCount(l.Theme, l.Payoff, others));
            }
            return a with
            {
                Copies = k,
                Craft = CraftFor(card, k),
                CraftRarity = rarity,
                Links = links.Sum(l => l.Count),
                LinkThemes = links,
                SynergyGain = _owner.Synergy(pairsAfter, copiesAfter) - _owner.Synergy(_pairs, _spellCopies),
                Cuts = spellCuts,
            };
        }

        public void Commit(Addition a)
        {
            _changesLeft -= a.Copies;
            _budget[(int)a.CraftRarity] -= a.Craft;
            _protected.Add(a.Card.Id);
            foreach (var (card, n) in a.Cuts)
            {
                _cut[card] = _cut.GetValueOrDefault(card) + n;
                if (a.Kind == SwapKind.Mana && _owner._basicColors.TryGetValue(card.Id, out var color)) _basics[color] -= n;
                else if ((_spells[card] -= n) <= 0) _spells.Remove(card);
            }
            if (a.Kind == SwapKind.Mana)
            {
                _lands[a.Card] = _lands.GetValueOrDefault(a.Card) + a.Copies;
                if (a.Tapped) _tapped += a.Copies;
                return;
            }
            _spells[a.Card] = _spells.GetValueOrDefault(a.Card) + a.Copies;
            _free = Math.Max(0, _free - (a.Copies - a.Cuts.Sum(c => c.Copies)));
            (_pairs, _spellCopies) = Measure(_spells);
        }

        public IReadOnlyList<(Card Card, int Copies)> Cuts() => _cut.Select(kv => (kv.Key, kv.Value)).ToList();

        /// <summary>
        /// The deck list after the changes, in the order of <paramref name="original"/>: counts updated, emptied cards gone, a new card in
        /// the place of the first card of its kind (spell or land) it emptied, or after the last card of its kind.
        /// </summary>
        public List<(Card Card, int Copies)> ListIn(List<(Card Card, int Copies)> original)
        {
            var copies = new Dictionary<int, int>();
            foreach (var (card, n) in _spells) copies[card.Id] = n;
            foreach (var (card, n) in _lands) copies[card.Id] = n;
            foreach (var (color, n) in _basics)
                if (_owner._index.Basics.TryGetValue(color, out var basic)) copies[basic.Id] = n;
            var placed = new HashSet<int>(original.Select(x => x.Card.Id));
            var news = _spells.Keys.Concat(_lands.Keys).Where(c => !placed.Contains(c.Id)).ToList();
            var result = new List<(Card Card, int Copies)>();
            foreach (var (card, _) in original)
            {
                var n = copies.GetValueOrDefault(card.Id);
                if (n > 0)
                {
                    result.Add((card, n));
                    continue;
                }
                var replacement = news.FirstOrDefault(c => c.IsLand == card.IsLand);
                if (replacement is null) continue;
                news.Remove(replacement);
                result.Add((replacement, copies[replacement.Id]));
            }
            foreach (var card in news)
            {
                var at = card.IsLand ? result.FindIndex(x => x.Card.IsBasicLand) : result.FindLastIndex(x => !x.Card.IsLand) + 1;
                result.Insert(at < 0 ? result.Count : at, (card, copies[card.Id]));
            }
            return result;
        }

        /// <summary>Basics of the land's colors to replace, the most played color first, up to <paramref name="k"/>.</summary>
        private List<(Card Card, int Copies)> BasicCuts(Card land, int k)
        {
            var cuts = new List<(Card, int)>();
            var left = k;
            foreach (var color in Colors.Each(land.Produced & _unit.Colors).OrderByDescending(c => _basics.GetValueOrDefault(c)))
            {
                if (left == 0) break;
                if (!_owner._index.Basics.TryGetValue(color, out var basic)) continue;
                var n = Math.Min(left, _basics.GetValueOrDefault(color));
                if (n <= 0) continue;
                cuts.Add((basic, n));
                left -= n;
            }
            return cuts;
        }

        /// <summary>
        /// Copies to cut from <paramref name="after"/> (which already holds the new copies), one at a time: the copy working with the
        /// fewest other cards; never the new card or a protected card, and never a copy that takes the deck below one of its minimums while
        /// another copy is left. Ties go to the higher mana value, then the less played card. <paramref name="after"/> is changed.
        /// </summary>
        private List<(Card Card, int Copies)> SpellCuts(Dictionary<Card, int> after, Card adding, int k)
        {
            var quotas = _unit.Archetype.Quotas;
            var have = new int[quotas.Length];
            foreach (var (card, n) in after)
                foreach (var q in QuotaMatches(card)) have[q] += n;
            var cuts = new Dictionary<Card, int>();
            for (var i = 0; i < k; i++)
            {
                var (members, payoffs) = Counts(after);
                Card? best = null;
                var bestLinks = 0;
                var bestKeepsQuotas = false;
                foreach (var (card, n) in after)
                {
                    if (card.Id == adding.Id || _protected.Contains(card.Id)) continue;
                    var keepsQuotas = QuotaMatches(card).All(q => have[q] - 1 >= quotas[q].Min);
                    var links = LinksOf(card, n, members, payoffs);
                    if (best is null || (keepsQuotas && !bestKeepsQuotas) || (keepsQuotas == bestKeepsQuotas && Weaker(card, links, best, bestLinks)))
                    {
                        best = card;
                        bestLinks = links;
                        bestKeepsQuotas = keepsQuotas;
                    }
                }
                if (best is null) break;
                if ((after[best] -= 1) == 0) after.Remove(best);
                foreach (var q in QuotaMatches(best)) have[q]--;
                cuts[best] = cuts.GetValueOrDefault(best) + 1;
            }
            return cuts.Select(kv => (kv.Key, kv.Value)).ToList();
        }

        private static bool Weaker(Card a, int linksA, Card b, int linksB)
        {
            if (linksA != linksB) return linksA < linksB;
            if (a.EffectiveMv != b.EffectiveMv) return a.EffectiveMv > b.EffectiveMv;
            if (a.PopularityKey != b.PopularityKey) return a.PopularityKey > b.PopularityKey;
            return string.CompareOrdinal(a.Name, b.Name) > 0;
        }

        /// <summary>The unit's quotas the card counts toward.</summary>
        private int[] QuotaMatches(Card card)
        {
            if (_quotaMatches.TryGetValue(card.Id, out var matches)) return matches;
            var candidate = CandidatePool.Describe(_unit, new OwnedCard(card), 4);
            var quotas = _unit.Archetype.Quotas;
            matches = Enumerable.Range(0, quotas.Length).Where(q => DeckAssembler.MatchesCandidate(quotas[q].Match, candidate)).ToArray();
            _quotaMatches[card.Id] = matches;
            return matches;
        }

        private bool IsTapped(Card card) => _tappedTag >= 0 && card.HasTag(_tappedTag);

        /// <summary>Link pairs counted from both ends, as <see cref="DeckAssembler.LinkDeck"/> does, and the spell copies.</summary>
        private (long Pairs, int Copies) Measure(Dictionary<Card, int> spells)
        {
            var (members, payoffs) = Counts(spells);
            var copies = 0;
            var pairs = 0L;
            foreach (var (card, n) in spells)
            {
                copies += n;
                foreach (var l in card.ThemeLinks)
                {
                    var others = l.Payoff ? members[l.Theme] : payoffs[l.Theme];
                    if (card.ThemeLinks.Contains(new ThemeLink(l.Theme, !l.Payoff))) others -= n;
                    if (others > 0) pairs += (long)n * others;
                }
            }
            return (pairs, copies);
        }
    }
}
