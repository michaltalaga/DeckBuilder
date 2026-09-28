using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Assembly;

/// <summary>Deterministic quota-driven greedy assembly of a 60-card deck for one analysis unit.</summary>
public sealed class DeckAssembler
{
    public const int DeckSize = 60;
    public const int Buckets = 6;

    private readonly CardIndex _index;
    private readonly EngineSettings _settings;

    public DeckAssembler(CardIndex index, EngineSettings settings)
    {
        _index = index;
        _settings = settings;
    }

    /// <summary>Builds the deck; without <paramref name="explain"/> the picks list no runners-up (the same cards, several times faster, for ranking).</summary>
    public Deck Build(FeasibilityResult feasibility, Format? format = null, bool explain = true)
    {
        var unit = feasibility.Unit;
        var archetype = unit.Archetype;
        var pool = feasibility.Pool;
        var landRange = archetype.Lands;

        var landCount = Math.Clamp(23, landRange.Min, landRange.Max);
        var selection = SelectSpells(pool, archetype, DeckSize - landCount, explain);
        var computed = (int)Math.Round(_settings.Assembly.LandIntercept + _settings.Assembly.LandSlope * selection.AverageMv, MidpointRounding.AwayFromZero);
        var finalLands = Math.Clamp(computed, landRange.Min, landRange.Max);
        if (finalLands != landCount && selection.TotalCopies > 0)
        {
            landCount = finalLands;
            selection = SelectSpells(pool, archetype, DeckSize - landCount, explain);
        }

        var padded = DeckSize - landCount - selection.TotalCopies;
        var warnings = new List<DeckWarning>(selection.Warnings);
        if (padded > 0) warnings.Add(new DeckWarning(WarningKind.PaddedWithBasics, "", padded, 0));

        var manaBase = ManaBaseBuilder.Build(unit, pool, selection.Entries, landCount + padded, _settings.Assembly, _index);
        warnings.AddRange(manaBase.Warnings);

        var deck = new Deck
        {
            Unit = unit,
            Feasibility = feasibility,
            Spells = selection.Entries,
            NonbasicLands = manaBase.Nonbasics,
            Basics = manaBase.Basics,
            BasicCards = _index.Basics,
            LandCount = landCount + padded,
            PaddedBasics = padded,
            AverageMv = selection.AverageMv,
            Curve = selection.CurveActual,
            CurveTarget = selection.CurveTarget,
            Sources = manaBase.Sources,
            QuotaStatus = selection.QuotaStatus,
            Warnings = warnings,
        };

        DeckValidator.Validate(deck, format);
        deck.Coherence = CoherenceScorer.Score(deck, _settings.Coherence);
        LinkDeck(deck);
        return deck;
    }

    /// <summary>
    /// The deck of an explicit card list (an improved or saved deck) for the unit of <paramref name="feasibility"/>: entries in list order,
    /// owned copies from <paramref name="collection"/> (cards not owned have no <see cref="DeckEntry.Owned"/>), curve, mana sources, quotas,
    /// links and synergy as for a built deck. Rule problems (size, copies, colors, legality) become warnings, never exceptions:
    /// a saved list may break a rule after a rotation or a ban.
    /// </summary>
    public Deck Evaluate(FeasibilityResult feasibility, IReadOnlyList<(Card Card, int Copies)> list, Collection collection, Format? format)
    {
        var unit = feasibility.Unit;
        var archetype = unit.Archetype;
        var pooled = new Dictionary<int, Candidate>();
        foreach (var c in feasibility.Pool.Spells) pooled[c.Card.Id] = c;
        foreach (var c in feasibility.Pool.Lands) pooled[c.Card.Id] = c;
        var owned = new Dictionary<int, OwnedCard>(collection.Cards.Count);
        foreach (var o in collection.Cards) owned[o.Card.Id] = o;

        var copies = new Dictionary<int, int>();
        var order = new List<Card>();
        foreach (var (card, n) in list)
        {
            if (n <= 0) continue;
            if (!copies.TryAdd(card.Id, n)) copies[card.Id] += n;
            else order.Add(card);
        }

        var spells = new List<DeckEntry>();
        var lands = new List<DeckEntry>();
        var basics = new Dictionary<Color, int>();
        var candidates = new Dictionary<DeckEntry, Candidate>();
        var warnings = new List<DeckWarning>();
        foreach (var card in order)
        {
            var n = copies[card.Id];
            var basicColor = BasicColor(card);
            if (basicColor != Color.None)
            {
                basics[basicColor] = basics.GetValueOrDefault(basicColor) + n;
                continue;
            }
            var ownedCard = owned.GetValueOrDefault(card.Id);
            var candidate = pooled.GetValueOrDefault(card.Id) ?? CandidatePool.Describe(unit, ownedCard ?? new OwnedCard(card), 4);
            var kind = candidate.Fit > 0 || card.ThemeLinks.Length > 0 ? PickKind.Primary : PickKind.Filler;
            var entry = new DeckEntry
            {
                Card = card,
                Owned = ownedCard,
                Role = card.IsLand ? DeckRole.Land : RoleOf(candidate, kind),
                Fit = candidate.Fit,
                Hits = candidate.Hits,
                Copies = n,
            };
            candidates[entry] = candidate;
            (card.IsLand ? lands : spells).Add(entry);

            var limit = format is { } rf && card.IsRestricted(rf) ? 1 : 4;
            if (n > limit && !card.IsBasicLand) warnings.Add(new DeckWarning(WarningKind.TooManyCopies, card.Name, n, limit));
            if (!Colors.IsSubsetOf(card.Identity, unit.Colors)) warnings.Add(new DeckWarning(WarningKind.OffColor, card.Name, 0, 0));
            if (format is { } f && !card.IsLegal(f)) warnings.Add(new DeckWarning(WarningKind.NotLegal, card.Name, 0, 0));
        }

        var xMv = _settings.Assembly.XSpellMv;
        var spellCopies = spells.Sum(e => e.Copies);
        var curve = new int[Buckets];
        var mvSum = 0.0;
        foreach (var e in spells)
        {
            curve[BucketOf(e.Card, xMv)] += e.Copies;
            mvSum += e.Copies * (e.Card.Cost.HasX ? Math.Max(e.Card.EffectiveMv, xMv) : e.Card.EffectiveMv);
        }

        var quotaStatus = new List<(Quota, int)>();
        foreach (var quota in archetype.Quotas)
        {
            var have = spells.Where(e => MatchesCandidate(quota.Match, candidates[e])).Sum(e => e.Copies);
            quotaStatus.Add((quota, have));
            if (have < quota.Min) warnings.Add(new DeckWarning(WarningKind.UnmetQuota, quota.Key, have, quota.Min));
        }

        var sources = new int[5];
        for (var i = 0; i < 5; i++)
        {
            var color = Colors.Wubrg[i];
            sources[i] = basics.GetValueOrDefault(color) + lands.Where(e => (e.Card.Produced & color) != 0).Sum(e => e.Copies);
        }

        var landCount = lands.Sum(e => e.Copies) + basics.Values.Sum();
        var total = spellCopies + landCount;
        if (total != DeckSize) warnings.Add(new DeckWarning(WarningKind.WrongSize, "", total, DeckSize));

        var deck = new Deck
        {
            Unit = unit,
            Feasibility = feasibility,
            Spells = spells,
            NonbasicLands = lands,
            Basics = basics,
            BasicCards = _index.Basics,
            LandCount = landCount,
            PaddedBasics = 0,
            AverageMv = spellCopies == 0 ? 0 : Math.Round(mvSum / spellCopies, 2),
            Curve = curve,
            CurveTarget = ScaleCurve(archetype.Curve, spellCopies),
            Sources = sources,
            QuotaStatus = quotaStatus,
            Warnings = warnings,
        };
        deck.Coherence = CoherenceScorer.Score(deck, _settings.Coherence);
        LinkDeck(deck);
        return deck;
    }

    /// <summary>
    /// A deck the player builds card by card: the spells (and nonbasic lands) chosen so far, with the rest of the mana base added
    /// the way built decks get theirs (owned lands of the deck's colors, then basics by colored pips), as many lands as the curve
    /// wants but never past 60 cards. Fewer spells than slots leave the deck short of 60 (a warning says how short).
    /// </summary>
    /// <param name="addLands">False keeps the deck to the cards chosen: the player asks for a mana base when they want one.</param>
    public Deck Complete(FeasibilityResult feasibility, IReadOnlyList<(Card Card, int Copies)> cards, Collection collection, Format? format, bool addLands = true)
    {
        var unit = feasibility.Unit;
        var range = unit.Archetype.Lands;
        var spells = cards.Where(x => !x.Card.IsLand && x.Copies > 0).ToList();
        // Lands the player chose, basics included: they are part of the deck, and the mana base only fills what is left.
        var chosenLands = cards.Where(x => x.Card.IsLand && x.Copies > 0).ToList();
        var spellCopies = spells.Sum(x => x.Copies);
        var xMv = _settings.Assembly.XSpellMv;
        var averageMv = spellCopies == 0 ? 0 : spells.Sum(x => x.Copies * (x.Card.Cost.HasX ? Math.Max(x.Card.EffectiveMv, xMv) : x.Card.EffectiveMv)) / (double)spellCopies;
        // Lands fill the deck to 60 once the spells leave room for no more than the most lands it plays (never fewer than the least);
        // before that, as many as the curve wants.
        var landCount = DeckSize - spellCopies <= range.Max
            ? Math.Max(range.Min, DeckSize - spellCopies)
            : Math.Clamp((int)Math.Round(_settings.Assembly.LandIntercept + _settings.Assembly.LandSlope * averageMv, MidpointRounding.AwayFromZero), range.Min, range.Max);

        var list = new List<(Card Card, int Copies)>(spells);
        list.AddRange(chosenLands);
        var open = addLands ? landCount - chosenLands.Sum(x => x.Copies) : 0;
        if (open > 0 && unit.Colors != Color.None)
        {
            var chosenIds = chosenLands.Select(x => x.Card.Id).ToHashSet();
            var pool = CandidatePool.Build(unit, new Collection(collection.Cards.Where(o => !chosenIds.Contains(o.Card.Id)).ToList(), new MatchReport()), format);
            var entries = spells.Select(x => new DeckEntry { Card = x.Card, Owned = null, Role = DeckRole.Support, Fit = 0, Hits = [], Copies = x.Copies }).ToList();
            var manaBase = ManaBaseBuilder.Build(unit, pool, entries, open, _settings.Assembly, _index);
            list.AddRange(manaBase.Nonbasics.Select(e => (e.Card, e.Copies)));
            foreach (var color in Colors.Wubrg)
                if (manaBase.Basics.GetValueOrDefault(color) is > 0 and var n && _index.Basics.TryGetValue(color, out var basic)) list.Add((basic, n));
            // One entry per card: a basic the player chose and one the mana base added are the same card.
            list = list.GroupBy(x => x.Card.Id).Select(g => (g.First().Card, g.Sum(x => x.Copies))).ToList();
        }
        return Evaluate(feasibility, list, collection, format);
    }

    /// <summary>The color of a basic land the index keeps for that color (Plains → W); None for any other card.</summary>
    private Color BasicColor(Card card)
    {
        if (!card.IsBasicLand) return Color.None;
        foreach (var (color, basic) in _index.Basics)
            if (basic.Id == card.Id) return color;
        return Color.None;
    }

    /// <summary>
    /// How the deck's cards work together: in every theme, each member pairs with each payoff (a Cat with every card that rewards
    /// Cats, a lifelink card with every lifegain payoff). Gives every entry its links, and the deck its links per card and its
    /// synergy, 0-100 = 100 × links per card / (links per card + SynergyHalf).
    /// </summary>
    public void LinkDeck(Deck deck)
    {
        var themes = _index.Themes.Count;
        var members = new int[themes];
        var payoffs = new int[themes];
        foreach (var e in deck.Spells)
            foreach (var l in e.Card.ThemeLinks) (l.Payoff ? payoffs : members)[l.Theme] += e.Copies;

        var pairs = 0L;
        foreach (var e in deck.Spells)
        {
            var links = new List<ThemeLinkCount>();
            foreach (var l in e.Card.ThemeLinks)
            {
                // A Cat that rewards Cats does not reward itself.
                var others = l.Payoff ? members[l.Theme] : payoffs[l.Theme];
                if (e.Card.ThemeLinks.Contains(new ThemeLink(l.Theme, !l.Payoff))) others -= e.Copies;
                if (others <= 0) continue;
                links.Add(new ThemeLinkCount(l.Theme, l.Payoff, others));
                pairs += (long)e.Copies * others;
            }
            e.Links = links;
        }
        var perCard = deck.SpellCopies == 0 ? 0 : pairs / (double)deck.SpellCopies;
        deck.LinksPerCard = Math.Round(perCard, 1);
        deck.Synergy = Math.Round(100 * perCard / (perCard + _settings.Assembly.SynergyHalf), 1);
    }

    /// <summary>Spell copies that need the unit's least-used color (a colored or hybrid pip of it); the whole deck for mono-color units.</summary>
    public static int MinorColorCopies(Deck deck)
    {
        var min = int.MaxValue;
        foreach (var color in Colors.Each(deck.Unit.Colors))
        {
            var n = 0;
            foreach (var e in deck.Spells) if (e.Card.Cost.PipWeight(color) > 0) n += e.Copies;
            min = Math.Min(min, n);
        }
        return deck.Unit.ColorCount <= 1 || min == int.MaxValue ? deck.SpellCopies : min;
    }

    public static int BucketOf(Card card, int xSpellMv)
    {
        var mv = card.Cost.HasX ? Math.Max(card.EffectiveMv, xSpellMv) : card.EffectiveMv;
        return Math.Clamp(mv, 0, Buckets - 1);
    }

    internal sealed class Selection
    {
        public required List<DeckEntry> Entries { get; init; }
        public required int TotalCopies { get; init; }
        public required double AverageMv { get; init; }
        public required int[] CurveActual { get; init; }
        public required int[] CurveTarget { get; init; }
        public required List<(Quota Quota, int Have)> QuotaStatus { get; init; }
        public required List<DeckWarning> Warnings { get; init; }
    }

    internal Selection SelectSpells(CandidatePool pool, ArchetypeDefinition archetype, int slots, bool explain = true)
    {
        var candidates = pool.Spells;
        var n = candidates.Count;
        var weights = archetype.Weights;
        var xMv = _settings.Assembly.XSpellMv;
        var target = ScaleCurve(archetype.Curve, slots);
        var actual = new int[Buckets];
        var copies = new int[n];
        var buckets = new int[n];
        var quotaMatches = new int[n][];
        var quotas = archetype.Quotas;
        var quotaHave = new int[quotas.Length];

        for (var i = 0; i < n; i++)
        {
            buckets[i] = BucketOf(candidates[i].Card, xMv);
            var matches = new List<int>();
            for (var q = 0; q < quotas.Length; q++)
                if (MatchesCandidate(quotas[q].Match, candidates[i])) matches.Add(q);
            quotaMatches[i] = matches.ToArray();
        }

        // Links to the cards already picked: a payoff gains one per member of its theme in the deck, a member one per payoff.
        var membersIn = new int[_index.Themes.Count];
        var payoffsIn = new int[_index.Themes.Count];
        int LinkGain(Candidate c)
        {
            var gain = 0;
            foreach (var l in c.Card.ThemeLinks) gain += l.Payoff ? membersIn[l.Theme] : payoffsIn[l.Theme];
            return gain;
        }

        var entries = new Dictionary<int, DeckEntry>();
        var order = new List<int>();
        var total = 0;
        var fillerCopies = 0;
        var scores = new double[n];
        var tiers = new int[n];
        var runnerBuffer = new List<(int Index, double Score)>();

        while (total < slots)
        {
            var bestTier = int.MaxValue;
            var best = -1;
            for (var i = 0; i < n; i++)
            {
                tiers[i] = int.MaxValue;
                var c = candidates[i];
                if (copies[i] >= c.MaxCopies) continue;

                var quotaPart = 0.0;
                foreach (var q in quotaMatches[i])
                    if (quotaHave[q] < quotas[q].Min) quotaPart += quotas[q].Priority;

                var linkGain = LinkGain(c);
                var tier = Tier(c, quotaPart, linkGain);
                if (tier == int.MaxValue) continue;

                var curveGain = actual[buckets[i]] < target[buckets[i]] ? 1.0 : -0.5 * (actual[buckets[i]] - target[buckets[i]] + 1);
                var fitPart = FitPart(c, tier, weights, linkGain);
                var score = fitPart + weights.Quota * quotaPart + weights.Curve * curveGain - weights.Dup * copies[i];
                scores[i] = score;
                tiers[i] = tier;

                if (tier < bestTier || (tier == bestTier && Better(c, candidates[best], score, scores[best])))
                {
                    bestTier = tier;
                    best = i;
                }
            }

            if (best < 0) break;

            var chosen = candidates[best];
            var chosenBucket = buckets[best];
            var linkGainChosen = LinkGain(chosen);
            foreach (var l in chosen.Card.ThemeLinks)
            {
                if (l.Payoff) payoffsIn[l.Theme]++;
                else membersIn[l.Theme]++;
            }
            var quotasAdvanced = new List<QuotaProgress>();
            foreach (var q in quotaMatches[best])
            {
                if (quotaHave[q] < quotas[q].Min) quotasAdvanced.Add(new QuotaProgress(quotas[q], quotaHave[q] + 1));
                quotaHave[q]++;
            }

            // The best few of the same tier, by insertion into a short list: a full sort per pick dominated the build time.
            runnerBuffer.Clear();
            var runnersWanted = explain ? _settings.Assembly.RunnersUp : 0;
            for (var i = 0; i < n && runnersWanted > 0; i++)
            {
                if (i == best || tiers[i] != bestTier) continue;
                var at = runnerBuffer.Count;
                while (at > 0 && RunnerBefore(i, scores[i], runnerBuffer[at - 1].Index, runnerBuffer[at - 1].Score)) at--;
                if (at >= runnersWanted) continue;
                runnerBuffer.Insert(at, (i, scores[i]));
                if (runnerBuffer.Count > runnersWanted) runnerBuffer.RemoveAt(runnersWanted);
            }
            var runners = runnerBuffer.Select(r => new RunnerUp(candidates[r.Index].Card, Math.Round(r.Score, 2))).ToArray();

            var quotaPartChosen = 0.0;
            foreach (var p in quotasAdvanced) quotaPartChosen += p.Quota.Priority;
            var curveGainChosen = actual[chosenBucket] < target[chosenBucket] ? 1.0 : -0.5 * (actual[chosenBucket] - target[chosenBucket] + 1);
            var kind = bestTier == 0 ? PickKind.Primary : PickKind.Filler;

            if (!entries.TryGetValue(best, out var entry))
            {
                entry = new DeckEntry
                {
                    Card = chosen.Card,
                    Owned = chosen.Owned,
                    Role = RoleOf(chosen, kind),
                    Fit = chosen.Fit,
                    Hits = chosen.Hits,
                };
                entries[best] = entry;
                order.Add(best);
            }

            entry.Picks.Add(new PickExplanation
            {
                CopyIndex = copies[best] + 1,
                Kind = kind,
                Score = Math.Round(scores[best], 2),
                FitPart = Math.Round(FitPart(chosen, bestTier, weights, linkGainChosen), 2),
                QuotaPart = Math.Round(weights.Quota * quotaPartChosen, 2),
                CurvePart = Math.Round(weights.Curve * curveGainChosen, 2),
                DupPart = Math.Round(-weights.Dup * copies[best], 2),
                Bucket = chosenBucket,
                BucketBelowTarget = actual[chosenBucket] < target[chosenBucket],
                QuotasAdvanced = quotasAdvanced,
                RunnersUp = runners,
            });
            entry.Copies++;
            copies[best]++;
            actual[chosenBucket]++;
            total++;
            if (kind == PickKind.Filler) fillerCopies++;
        }

        // Runner-up order: higher score, then more popular, then ordinal name.
        bool RunnerBefore(int a, double scoreA, int b, double scoreB)
        {
            if (scoreA != scoreB) return scoreA > scoreB;
            var pa = candidates[a].Card.PopularityKey;
            var pb = candidates[b].Card.PopularityKey;
            if (pa != pb) return pa < pb;
            return string.CompareOrdinal(candidates[a].Card.Name, candidates[b].Card.Name) < 0;
        }

        var warnings = new List<DeckWarning>();
        var quotaStatus = new List<(Quota, int)>();
        for (var q = 0; q < quotas.Length; q++)
        {
            quotaStatus.Add((quotas[q], quotaHave[q]));
            if (quotaHave[q] < quotas[q].Min) warnings.Add(new DeckWarning(WarningKind.UnmetQuota, quotas[q].Key, quotaHave[q], quotas[q].Min));
        }
        if (fillerCopies > 0) warnings.Add(new DeckWarning(WarningKind.FillerUsed, "", fillerCopies, 0));
        if (total == 0) warnings.Add(new DeckWarning(WarningKind.NoCandidates, "", 0, slots));

        var list = order.Select(i => entries[i]).ToList();
        var mvSum = 0.0;
        foreach (var e in list) mvSum += e.Copies * (e.Card.Cost.HasX ? Math.Max(e.Card.EffectiveMv, xMv) : e.Card.EffectiveMv);

        return new Selection
        {
            Entries = list,
            TotalCopies = total,
            AverageMv = total == 0 ? 0 : Math.Round(mvSum / total, 2),
            CurveActual = actual,
            CurveTarget = target,
            QuotaStatus = quotaStatus,
            Warnings = warnings,
        };
    }

    /// <summary>A primary pick weighs its selector fit and the links it adds to the deck; fillers compete on curve and popularity only.</summary>
    private double FitPart(Candidate c, int tier, AssemblyWeights weights, int linkGain)
        => tier == 0 ? weights.Archetype * (c.Fit + c.PipPenalty + _settings.Assembly.LinkWeight * linkGain) : 0.0;

    private int Tier(Candidate c, double quotaPart, int linkGain)
    {
        if (c.Fit > 0 || quotaPart > 0 || (linkGain > 0 && c.Fit == 0)) return 0;
        if (c.Fit < 0) return int.MaxValue;
        var card = c.Card;
        var interactive = card.IsCreature || (card.Roles & (Role.Removal | Role.CheapInteraction)) != 0;
        if (interactive && card.EffectiveMv <= _settings.Assembly.FillerMaxMv) return 1;
        if (card.EffectiveMv <= 5) return 2;
        return int.MaxValue;
    }

    /// <summary>Quota selectors may name an archetype group (engine, payoff, fuel, support) besides card conditions.</summary>
    public static bool MatchesCandidate(Selector selector, Candidate candidate)
    {
        if (selector.Group is not null)
        {
            if (!Enum.TryParse<SelectorGroup>(selector.Group, ignoreCase: true, out var group)) return false;
            if (!candidate.HasGroup(group)) return false;
        }
        return selector.Matches(candidate.Card);
    }

    /// <summary>Higher score wins; ties go to the more popular card, then the ordinal-first name.</summary>
    private static bool Better(Candidate a, Candidate b, double scoreA, double scoreB)
    {
        if (scoreA != scoreB) return scoreA > scoreB;
        var pa = a.Card.PopularityKey;
        var pb = b.Card.PopularityKey;
        if (pa != pb) return pa < pb;
        return string.CompareOrdinal(a.Card.Name, b.Card.Name) < 0;
    }

    private static DeckRole RoleOf(Candidate c, PickKind kind)
    {
        if (c.HasGroup(SelectorGroup.Engine)) return DeckRole.Engine;
        if (c.HasGroup(SelectorGroup.Payoff)) return DeckRole.Payoff;
        if (c.HasGroup(SelectorGroup.Fuel)) return DeckRole.Fuel;
        if (c.HasGroup(SelectorGroup.Support)) return DeckRole.Support;
        if ((c.Card.Roles & Role.Removal) != 0) return DeckRole.Removal;
        return kind == PickKind.Filler ? DeckRole.Filler : DeckRole.Support;
    }

    /// <summary>Scales the archetype curve to the number of spell slots; largest remainders take the rounding leftovers.</summary>
    public static int[] ScaleCurve(CurveTarget[] curve, int slots)
    {
        var raw = new double[Buckets];
        var sum = 0.0;
        foreach (var t in curve)
        {
            var b = ParseBucket(t.Bucket);
            if (b < 0) continue;
            raw[b] += t.Count;
            sum += t.Count;
        }
        var target = new int[Buckets];
        if (sum <= 0 || slots <= 0) return target;
        var exact = new double[Buckets];
        var assigned = 0;
        for (var b = 0; b < Buckets; b++)
        {
            exact[b] = slots * raw[b] / sum;
            target[b] = (int)Math.Floor(exact[b]);
            assigned += target[b];
        }
        var remaining = slots - assigned;
        var byRemainder = Enumerable.Range(0, Buckets).OrderByDescending(b => exact[b] - target[b]).ThenBy(b => b).ToArray();
        for (var k = 0; k < remaining; k++) target[byRemainder[k % Buckets]]++;
        return target;
    }

    public static int ParseBucket(string bucket)
    {
        var b = bucket.Trim().TrimEnd('+');
        return int.TryParse(b, out var v) ? Math.Clamp(v, 0, Buckets - 1) : -1;
    }
}
