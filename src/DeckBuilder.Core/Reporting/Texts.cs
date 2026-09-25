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
        (WarningKind.UnmetQuota, _) => $"Quota not met: {w.Label} {w.Value}/{w.Target}",
        (WarningKind.FillerUsed, _) => $"{w.Value} cards are fillers with no archetype synergy",
        (WarningKind.PaddedWithBasics, _) => $"Ran out of cards: {w.Value} extra basic lands added",
        (WarningKind.FewSources, _) => $"Few {w.Label} sources: {w.Value} (want {w.Target}) for double-pip cards",
        _ => "No cards match the archetype",
    };

    public static string GateFailure(GateFailure f, CardIndex index, Language lang)
        => lang == Language.Pl
            ? $"potrzeba {f.Need} kart: {Selector(f.Selector, index, lang)}, masz {f.Have}"
            : $"needs {f.Need} cards: {Selector(f.Selector, index, lang)}, you have {f.Have}";

    /// <summary>One line: why this card is in the deck.</summary>
    public static string EntryReason(DeckEntry e, CardIndex index, Language lang)
    {
        var sb = new StringBuilder();
        if (e.RatedFit >= 0 && e.Role != DeckRole.Land)
            sb.Append(lang == Language.Pl ? "dopasowanie " : "fit ").Append(e.RatedFit).Append("/10, ")
              .Append(lang == Language.Pl ? "siła " : "strength ").Append(e.Card.Rating).Append("/10 · ");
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
