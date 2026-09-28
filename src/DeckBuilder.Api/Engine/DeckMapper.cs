using System.Globalization;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Reporting;
using DeckBuilder.Core.Workflow;

namespace DeckBuilder.Api.Engine;

/// <summary>Turns engine results into the wire shapes, with every explanation worded in the requested language.</summary>
public static class DeckMapper
{
    public static string LangCode(Language lang) => lang == Language.Pl ? "pl" : "en";

    public static Language ParseLang(string? code) => string.Equals(code, "pl", StringComparison.OrdinalIgnoreCase) ? Language.Pl : Language.En;

    public static AnalyzeResponse Failed(string version, Language lang, ParsedCollection parsed) => new(
        version,
        LangCode(lang),
        ToParsedInfo(parsed),
        new ReportDto(parsed.Rows.Count, 0, 0, 0, [], [], []),
        [],
        new Dictionary<string, DeckDto>(),
        parsed.Error ?? "unknown");

    public static AnalyzeResponse ToResponse(string version, Language lang, ParsedCollection parsed, Collection collection, AnalysisResult result, CardIndex index)
    {
        var ranked = result.Ranked.Select(r => ToRanked(r, index, lang, result.Built.GetValueOrDefault(r.Unit.Id))).ToList();
        var decks = new Dictionary<string, DeckDto>(result.Decks.Count, StringComparer.Ordinal);
        foreach (var (id, deck) in result.Decks) decks[id] = ToDeck(deck, index, lang);
        return new AnalyzeResponse(version, LangCode(lang), ToParsedInfo(parsed), ToReport(collection.Report), ranked, decks, null);
    }

    public static ParsedInfo ToParsedInfo(ParsedCollection parsed)
        => new(parsed.ProviderId, parsed.ProviderName);

    public static ReportDto ToReport(MatchReport report) => new(
        report.TotalRows,
        report.MatchedRows,
        report.MatchedCards,
        report.MatchedCopies,
        report.Fuzzy.Select(f => new FuzzyDto(f.Line, f.RawName, f.Card.Name, f.Distance)).ToList(),
        report.Unmatched.Select(u => new UnmatchedDto(u.Line, u.Name, u.Quantity, u.Suggestion)).ToList(),
        report.Excluded.Select(e => new ExcludedDto(e.Line, e.Name, e.Quantity, e.Reason)).ToList());

    /// <summary>A buildable unit carries its built deck: synergy (the ranking), summary and card names; the others keep their feasibility score.</summary>
    public static RankedUnitDto ToRanked(FeasibilityResult f, CardIndex index, Language lang, Deck? deck = null) => new(
        f.Unit.Id,
        f.Unit.Archetype.Id,
        f.Unit.Archetype.Name.Get(lang),
        f.Unit.Archetype.Description.Get(lang),
        f.Unit.ColorCode,
        deck?.Synergy ?? f.Score,
        f.PassesGate,
        f.Failures.Select(x => Texts.GateFailure(x, index, lang)).ToList(),
        ToComponents(f),
        deck is null ? "" : Texts.DeckSummary(deck, index, lang),
        deck?.Spells.Concat(deck.NonbasicLands).Select(e => e.Card.Name).Distinct().ToList());

    private static ComponentsDto ToComponents(FeasibilityResult f)
        => new(Round3(f.Engine), Round3(f.Payoff), Round3(f.Fuel), Round3(f.Support), Round3(f.Depth), Round3(f.Mana));

    public static DeckDto ToDeck(Deck deck, CardIndex index, Language lang)
    {
        var unit = deck.Unit;
        var basics = new List<BasicDto>();
        foreach (var color in Colors.Wubrg)
        {
            var n = deck.Basics.GetValueOrDefault(color);
            if (n > 0) basics.Add(new BasicDto(Colors.Letter(color).ToString(), Colors.BasicLandName(color), n));
        }
        var highlights = deck.Spells
            .Where(e => e.Role == DeckRole.Engine)
            .OrderByDescending(e => e.Copies).ThenBy(e => e.Card.PopularityKey)
            .Take(3)
            .Select(e => $"{e.Copies}× {e.Card.Name}")
            .ToList();
        return new DeckDto(
            deck.Id,
            unit.Archetype.Name.Get(lang),
            unit.Archetype.Description.Get(lang),
            unit.ColorCode,
            deck.Feasibility.Score,
            Math.Round(deck.Coherence.Total, 1),
            deck.Synergy,
            deck.LinksPerCard,
            Texts.DeckSummary(deck, index, lang),
            deck.TotalCards,
            deck.LandCount,
            Math.Round(deck.AverageMv, 2),
            highlights,
            deck.Warnings.Select(w => new WarningDto(w.Kind.ToString().ToLowerInvariant(), Texts.Warning(w, lang))).ToList(),
            ToComponents(deck.Feasibility),
            deck.Creatures.Select(e => ToEntry(e, index, lang)).ToList(),
            deck.Noncreatures.Select(e => ToEntry(e, index, lang)).ToList(),
            deck.NonbasicLands.Select(e => ToEntry(e, index, lang)).ToList(),
            basics,
            deck.Curve,
            deck.CurveTarget,
            Colors.Each(unit.Colors).Select(c => new SourceDto(Colors.Letter(c).ToString(), deck.SourcesFor(c))).ToList(),
            deck.QuotaStatus.Select(q => new QuotaDto(Texts.Selector(q.Quota.Match, index, lang), q.Have, q.Quota.Min)).ToList(),
            new ExportDto(
                DeckExporter.Export(deck, ExportFormat.Moxfield),
                DeckExporter.Export(deck, ExportFormat.Archidekt),
                DeckExporter.Export(deck, ExportFormat.Arena)));
    }

    private static EntryDto ToEntry(DeckEntry e, CardIndex index, Language lang)
    {
        var card = e.Card;
        return new EntryDto(
            card.Name,
            e.Copies,
            e.Owned?.Quantity ?? 0,
            card.ManaCostText,
            card.TypeLine,
            e.Role.ToString().ToLowerInvariant(),
            Texts.EntryReason(e, index, lang),
            e.Picks.Select(p => Texts.PickDetails(p, index, lang)).ToList(),
            card.Tags.Select(h => new TagDto(index.GetTag(h.TagId)?.Name.Get(lang) ?? h.TagId.ToString(CultureInfo.InvariantCulture), Texts.TagProvenance(h, index, lang))).ToList(),
            CardImages.Url(card, e.Owned),
            CardImages.Url(card, e.Owned, "normal"),
            card.HasBackFace ? CardImages.Url(card, e.Owned, "normal", back: true) : null,
            RarityKey(card.ArenaRarity ?? card.Rarity));
    }

    /// <summary>"common", "uncommon", "rare" or "mythic" (special printings count as mythic).</summary>
    public static string RarityKey(Rarity rarity) => rarity switch
    {
        Rarity.Common => "common",
        Rarity.Uncommon => "uncommon",
        Rarity.Rare => "rare",
        _ => "mythic",
    };

    private static double Round3(double value) => Math.Round(value, 3);
}
