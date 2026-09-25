using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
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
