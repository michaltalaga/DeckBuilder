using System.Globalization;
using System.Text;
using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Reporting;

/// <summary>Human-readable labels and explanation sentences in English and Polish.</summary>
public static class Texts
{
    public static string Role(DeckRole role, Language lang) => (role, lang) switch
    {
        (DeckRole.Engine, Language.Pl) => "silnik",
        (DeckRole.Payoff, Language.Pl) => "nagroda",
        (DeckRole.Fuel, Language.Pl) => "paliwo",
        (DeckRole.Support, Language.Pl) => "wsparcie",
        (DeckRole.Removal, Language.Pl) => "usuwanie",
        (DeckRole.Filler, Language.Pl) => "wypełniacz",
        (DeckRole.Land, Language.Pl) => "ląd",
        (DeckRole.Engine, _) => "engine",
        (DeckRole.Payoff, _) => "payoff",
        (DeckRole.Fuel, _) => "fuel",
        (DeckRole.Support, _) => "support",
        (DeckRole.Removal, _) => "removal",
        (DeckRole.Filler, _) => "filler",
        _ => "land",
    };

    public static string Group(SelectorGroup group, Language lang) => (group, lang) switch
    {
        (SelectorGroup.Engine, Language.Pl) => "silnik",
        (SelectorGroup.Payoff, Language.Pl) => "nagroda",
        (SelectorGroup.Fuel, Language.Pl) => "paliwo",
        (SelectorGroup.Support, Language.Pl) => "wsparcie",
        (SelectorGroup.Avoid, Language.Pl) => "unikane",
        (SelectorGroup.Engine, _) => "engine",
        (SelectorGroup.Payoff, _) => "payoff",
        (SelectorGroup.Fuel, _) => "fuel",
        (SelectorGroup.Support, _) => "support",
        _ => "avoid",
    };

    public static string RoleName(string role, Language lang) => (role.ToLowerInvariant(), lang) switch
    {
        ("cheapcreature", Language.Pl) => "tani stwór",
        ("removal", Language.Pl) => "usuwanie",
        ("finisher", Language.Pl) => "finisher",
        ("cheapinteraction", Language.Pl) => "tania interakcja",
        ("manafixing", Language.Pl) => "poprawianie many",
        ("land", Language.Pl) => "ląd",
        ("fuel", Language.Pl) => "paliwo",
        ("cheapcreature", _) => "cheap creature",
        ("cheapinteraction", _) => "cheap interaction",
        ("manafixing", _) => "mana fixing",
        _ => role.ToLowerInvariant(),
    };

    /// <summary>Readable form of a selector: tag display name, role, type, subtype and mana-value bounds.</summary>
    public static string Selector(Selector s, CardIndex index, Language lang)
    {
        var parts = new List<string>(3);
        if (s.Tag is not null)
        {
            var tag = s.TagId >= 0 ? index.GetTag(s.TagId) : null;
            parts.Add(tag?.Name.Get(lang) ?? s.Tag);
        }
        if (s.Role is not null) parts.Add(RoleName(s.Role, lang));
        if (s.Group is not null) parts.Add(RoleName(s.Group, lang));
        if (s.Type is not null) parts.Add(lang == Language.Pl ? TypePl(s.Type) : s.Type.ToLowerInvariant());
        if (s.Subtype is not null) parts.Add(s.Subtype);
        if (s.MvMax is not null) parts.Add((lang == Language.Pl ? "koszt ≤ " : "mv ≤ ") + s.MvMax);
        if (s.MvMin is not null) parts.Add((lang == Language.Pl ? "koszt ≥ " : "mv ≥ ") + s.MvMin);
        return parts.Count == 0 ? (lang == Language.Pl ? "dowolna karta" : "any card") : string.Join(" ", parts);
    }

    private static string TypePl(string type) => type.ToLowerInvariant() switch
    {
        "creature" => "stwór",
        "land" => "ląd",
        "instant" => "czar natychmiastowy",
        "sorcery" => "obrzęd",
        "artifact" => "artefakt",
        "enchantment" => "urok",
        "planeswalker" => "wędrowiec",
        var t => t,
    };

    public static string TagProvenance(TagHit hit, CardIndex index, Language lang)
    {
        var parts = new List<string>(2);
        if ((hit.Sources & TagSource.Rule) != 0)
        {
            var rule = index.GetRule(hit.RuleId);
            var label = rule is null ? hit.RuleId.ToString(CultureInfo.InvariantCulture) : (rule.Summary.Length > 0 ? rule.Summary : rule.Key);
            parts.Add((lang == Language.Pl ? "reguła: " : "rule: ") + label);
        }
        if ((hit.Sources & TagSource.Tagger) != 0) parts.Add("Scryfall Tagger");
        return string.Join("; ", parts);
    }

    public static string Warning(DeckWarning w, Language lang) => (w.Kind, lang) switch
    {
        (WarningKind.UnmetQuota, Language.Pl) => $"Nie osiągnięto minimum: {w.Label} {w.Value}/{w.Target}",
        (WarningKind.FillerUsed, Language.Pl) => $"{w.Value} kart to wypełniacze bez synergii z archetypem",
        (WarningKind.PaddedWithBasics, Language.Pl) => $"Zabrakło kart: dodano {w.Value} dodatkowych lądów podstawowych",
        (WarningKind.FewSources, Language.Pl) => $"Mało źródeł many {w.Label}: {w.Value} (zalecane {w.Target}) przy kartach z podwójnym kosztem",
        (WarningKind.NoCandidates, Language.Pl) => "Brak kart pasujących do archetypu",
        (WarningKind.NotLegal, Language.Pl) => $"{w.Label}: niedozwolona w tym formacie",
        (WarningKind.OffColor, Language.Pl) => $"{w.Label}: poza kolorami talii",
        (WarningKind.TooManyCopies, Language.Pl) => $"{w.Label}: {w.Value} kopii, dozwolone {w.Target}",
        (WarningKind.WrongSize, Language.Pl) => $"Talia ma {w.Value} kart zamiast {DeckAssembler.DeckSize}",
        (WarningKind.UnmetQuota, _) => $"Quota not met: {w.Label} {w.Value}/{w.Target}",
        (WarningKind.FillerUsed, _) => $"{w.Value} cards are fillers with no archetype synergy",
        (WarningKind.PaddedWithBasics, _) => $"Ran out of cards: {w.Value} extra basic lands added",
        (WarningKind.FewSources, _) => $"Few {w.Label} sources: {w.Value} (want {w.Target}) for double-pip cards",
        (WarningKind.NotLegal, _) => $"{w.Label} is not legal in this format",
        (WarningKind.OffColor, _) => $"{w.Label} is outside the deck's colors",
        (WarningKind.TooManyCopies, _) => $"{w.Label}: {w.Value} copies, the limit is {w.Target}",
        (WarningKind.WrongSize, _) => $"The deck has {w.Value} cards instead of {DeckAssembler.DeckSize}",
        _ => "No cards match the archetype",
    };

    public static string GateFailure(GateFailure f, CardIndex index, Language lang)
        => lang == Language.Pl
            ? $"potrzeba {f.Need} kart: {Selector(f.Selector, index, lang)}, masz {f.Have}"
            : $"needs {f.Need} cards: {Selector(f.Selector, index, lang)}, you have {f.Have}";

    /// <summary>
    /// What the deck is built from: members and payoffs of its theme, and another theme it carries as well,
    /// e.g. "19 Vampires · 0 payoffs · also Lifegain". Empty when there is nothing to say.
    /// </summary>
    public static string DeckSummary(Deck deck, CardIndex index, Language lang)
    {
        var pl = lang == Language.Pl;
        var parts = new List<string>(3);
        var entries = deck.Spells.Concat(deck.NonbasicLands).ToList();
        var theme = deck.Unit.Archetype.Theme;
        if (theme is not null && index.TryGetTagId(theme.MemberTag, out var memberTag) && index.TryGetTagId(theme.PayoffTag, out var payoffTag))
        {
            var members = entries.Where(e => e.Card.HasTag(memberTag)).Sum(e => e.Copies);
            var payoffs = entries.Where(e => e.Card.HasTag(payoffTag)).Sum(e => e.Copies);
            parts.Add(pl ? $"{theme.Members.Get(lang)}: {members}" : $"{members} {theme.Members.Get(lang)}");
            var payoffLabel = theme.Payoffs.Get(lang);
            if (!pl && payoffs == 1 && payoffLabel.EndsWith('s')) payoffLabel = payoffLabel[..^1];
            parts.Add(pl ? $"{payoffLabel}: {payoffs}" : $"{payoffs} {payoffLabel}");
        }

        // The other theme with the most copies in the deck, when it is a real share of it.
        var copiesByTheme = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var e in deck.Spells)
        {
            var themes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var hit in e.Card.Tags)
            {
                var key = index.GetTag(hit.TagId)?.Key;
                if (key is null || !key.StartsWith("theme:", StringComparison.Ordinal)) continue;
                var id = key["theme:".Length..];
                if (id.EndsWith(":payoff", StringComparison.Ordinal)) id = id[..^":payoff".Length];
                if (id != deck.Unit.Archetype.Id) themes.Add(id);
            }
            foreach (var id in themes) copiesByTheme[id] = copiesByTheme.GetValueOrDefault(id) + e.Copies;
        }
        var best = copiesByTheme.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).FirstOrDefault();
        if (best.Key is not null && best.Value * 3 >= deck.SpellCopies && index.Meta.Archetypes.FirstOrDefault(a => a.Id == best.Key) is { } other)
            parts.Add((pl ? "także: " : "also ") + other.Name.Get(lang));
        return string.Join(" · ", parts);
    }

    /// <summary>One line: why this card is in the deck.</summary>
    public static string EntryReason(DeckEntry e, CardIndex index, Language lang)
    {
        if (e.Links.Count > 0) return Links(e, index, lang);
        var sb = new StringBuilder();
        var groups = e.Hits.Where(h => h.Group != SelectorGroup.Avoid).GroupBy(h => h.Group).OrderBy(g => g.Key).ToList();
        if (groups.Count > 0)
        {
            sb.Append(string.Join("; ", groups.Select(g => Group(g.Key, lang) + ": " + string.Join(", ", g.Select(h => Selector(h.Selector, index, lang)).Distinct()))));
        }
        else if (e.Role == DeckRole.Removal)
        {
            sb.Append(lang == Language.Pl ? "usuwanie" : "removal");
        }
        else if (e.Role == DeckRole.Land)
        {
            sb.Append(lang == Language.Pl ? "ląd w kolorach talii" : "land in the deck's colors");
        }
        else
        {
            sb.Append(lang == Language.Pl ? "wypełniacz: tania karta w kolorach talii" : "filler: cheap on-color card");
        }
        var avoided = e.Hits.Where(h => h.Group == SelectorGroup.Avoid).ToList();
        if (avoided.Count > 0)
            sb.Append(lang == Language.Pl ? " (minus: " : " (minus: ").Append(string.Join(", ", avoided.Select(h => Selector(h.Selector, index, lang)))).Append(')');
        return sb.ToString();
    }

    /// <summary>How the card works with the rest of the deck, its three strongest links, e.g. "rewards 20 Cats · Lifegain: 5 payoffs".</summary>
    public static string Links(DeckEntry e, CardIndex index, Language lang) => Links(e.Links, index, lang);

    public static string Links(IReadOnlyList<ThemeLinkCount> links, CardIndex index, Language lang)
    {
        var pl = lang == Language.Pl;
        var parts = new List<string>(links.Count);
        foreach (var link in links.OrderByDescending(l => l.Count).Take(3))
        {
            if (link.Theme >= index.Themes.Count) continue;
            var theme = index.Themes[link.Theme];
            var name = theme.Name.Get(lang);
            if (link.Payoff)
            {
                var members = theme.Theme!.Members.Get(lang);
                parts.Add(pl ? $"nagradza: {members} ({link.Count})" : $"rewards {link.Count} {members}");
            }
            else
            {
                parts.Add(pl ? $"{name}: nagrody {link.Count}" : $"{name}: {link.Count} {(link.Count == 1 ? "payoff" : "payoffs")}");
            }
        }
        return string.Join(" · ", parts);
    }

    /// <summary>Details of one pick: quotas advanced, curve slot, alternatives beaten.</summary>
    public static string PickDetails(PickExplanation p, CardIndex index, Language lang)
    {
        var parts = new List<string>();
        if (p.QuotasAdvanced.Count > 0)
            parts.Add((lang == Language.Pl ? "wypełnia minimum " : "fills quota ") + string.Join(", ", p.QuotasAdvanced.Select(q => $"{Selector(q.Quota.Match, index, lang)} {q.HaveAfter}/{q.Quota.Min}")));
        parts.Add(p.BucketBelowTarget
            ? (lang == Language.Pl ? $"wolne miejsce na krzywej ({BucketLabel(p.Bucket)})" : $"open curve slot ({BucketLabel(p.Bucket)})")
            : (lang == Language.Pl ? $"krzywa pełna ({BucketLabel(p.Bucket)})" : $"curve slot full ({BucketLabel(p.Bucket)})"));
        if (p.Kind == PickKind.Filler) parts.Add(lang == Language.Pl ? "wypełniacz" : "filler");
        if (p.RunnersUp.Count > 0)
            parts.Add((lang == Language.Pl ? "pokonał: " : "beat: ") + string.Join(", ", p.RunnersUp.Select(r => $"{r.Card.Name} ({r.Score.ToString("0.0", CultureInfo.InvariantCulture)})")));
        return string.Join("; ", parts);
    }

    public static string BucketLabel(int bucket) => bucket >= DeckAssembler.Buckets - 1 ? "5+" : bucket.ToString(CultureInfo.InvariantCulture);

    public static string ColorName(Color c, Language lang) => (c, lang) switch
    {
        (Color.W, Language.Pl) => "biały",
        (Color.U, Language.Pl) => "niebieski",
        (Color.B, Language.Pl) => "czarny",
        (Color.R, Language.Pl) => "czerwony",
        (Color.G, Language.Pl) => "zielony",
        (Color.W, _) => "white",
        (Color.U, _) => "blue",
        (Color.B, _) => "black",
        (Color.R, _) => "red",
        (Color.G, _) => "green",
        _ => lang == Language.Pl ? "bezkolorowy" : "colorless",
    };
}
