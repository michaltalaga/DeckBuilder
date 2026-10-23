using DeckBuilder.Contracts;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Design;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Reporting;

namespace DeckBuilder.Api.Engine;

/// <summary>Turns the engine's results into the wire shapes, with every text worded in the requested language.</summary>
public static class DeckMapper
{
    /// <summary>Most notes a plan sent by the app may carry, and most characters of each of its texts.</summary>
    private const int MaxNotes = 120;
    private const int MaxText = 1000;

    public static string LangCode(Language lang) => lang == Language.Pl ? "pl" : "en";

    public static Language ParseLang(string? code) => string.Equals(code, "pl", StringComparison.OrdinalIgnoreCase) ? Language.Pl : Language.En;

    public static AnalyzeResponse Failed(string version, Language lang, ParsedCollection parsed)
        => new(version, LangCode(lang), ToParsedInfo(parsed), new ReportDto(parsed.Rows.Count, 0, 0, 0, [], [], []), parsed.Error ?? "unknown");

    public static AnalyzeResponse ToResponse(string version, Language lang, ParsedCollection parsed, Collection collection)
        => new(version, LangCode(lang), ToParsedInfo(parsed), ToReport(collection.Report), null);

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

    /// <summary>
    /// A deck list as the app shows it: creatures, other spells, nonbasic lands and basics, each card with the copies owned and its role
    /// and reason from <paramref name="plan"/>; the curve, the sources of each of its colors, and the checks in words.
    /// </summary>
    public static DeckDto ToDeck(IReadOnlyList<(Card Card, int Copies)> list, Color colors, DeckStats stats, IReadOnlyList<DeckCheck> checks,
        Collection collection, DeckPlan? plan, Language lang)
    {
        var owned = DeckLists.Owned(collection);
        EntryDto Entry((Card Card, int Copies) x)
        {
            var note = plan?.NoteOf(x.Card.Name);
            return new EntryDto(
                x.Card.Name,
                x.Copies,
                owned.GetValueOrDefault(x.Card.Id),
                x.Card.ManaCostText,
                x.Card.TypeLine,
                note?.Roles ?? [],
                note?.Why ?? "",
                CardImages.Url(x.Card),
                CardImages.Url(x.Card, "normal"),
                x.Card.HasBackFace ? CardImages.Url(x.Card, "normal", back: true) : null,
                RarityKey(WildcardBudget.RarityOf(x.Card)));
        }
        static bool IsBasic(Card card) => card.IsBasicLand && Colors.TryBasicLandColor(card.Name, out _);

        var cards = list.Where(x => x.Copies > 0).ToList();
        var basics = new List<BasicDto>();
        foreach (var color in Colors.Wubrg)
        {
            var n = cards.Where(x => IsBasic(x.Card) && x.Card.Name == Colors.BasicLandName(color)).Sum(x => x.Copies);
            if (n > 0) basics.Add(new BasicDto(Colors.Letter(color).ToString(), Colors.BasicLandName(color), n));
        }
        return new DeckDto(
            Colors.ToCode(colors),
            stats.Cards,
            stats.Lands,
            stats.AverageMv,
            stats.Interaction,
            stats.Early,
            checks.Select(c => new WarningDto(c.Kind.ToString().ToLowerInvariant(), DeckChecks.Describe(c, lang))).ToList(),
            cards.Where(x => !x.Card.IsLand && x.Card.IsCreature).Select(Entry).ToList(),
            cards.Where(x => !x.Card.IsLand && !x.Card.IsCreature).Select(Entry).ToList(),
            cards.Where(x => x.Card.IsLand && !IsBasic(x.Card)).Select(Entry).ToList(),
            basics,
            stats.Curve,
            Colors.Each(colors).Select(c => new SourceDto(Colors.Letter(c).ToString(), stats.Sources[Colors.IndexOf(c)])).ToList(),
            new ExportDto(
                DeckExporter.Export(cards, ExportFormat.Moxfield),
                DeckExporter.Export(cards, ExportFormat.Archidekt),
                DeckExporter.Export(cards, ExportFormat.Arena)));
    }

    public static DeckPlanDto ToPlan(DeckPlan plan) => new(
        plan.Name,
        plan.Pace,
        plan.Plan,
        plan.Engine.Select(p => new EnginePackageDto(p.Name, p.Enablers, p.Payoffs, p.How)).ToList(),
        plan.Lands,
        plan.Notes.Select(n => new CardNoteDto(n.Name, n.Roles, n.Why)).ToList());

    /// <summary>A plan the app sent back (one Claude wrote for the deck), cut to sane sizes and to the known roles and paces.</summary>
    public static DeckPlan? FromPlan(DeckPlanDto? dto)
    {
        if (dto is null) return null;
        static string Cut(string? s) => (s ?? "").Trim() is var t && t.Length > MaxText ? t[..MaxText] : t;
        static List<string> Names(IReadOnlyList<string>? names) => (names ?? []).Select(Cut).Where(n => n.Length > 0).Take(60).ToList();
        return new DeckPlan(
            Cut(dto.Name),
            Paces.All.Contains(dto.Pace) ? dto.Pace : Paces.Midrange,
            Cut(dto.Plan),
            (dto.Engine ?? []).Take(6).Select(p => new EnginePackage(Cut(p.Name), Names(p.Enablers), Names(p.Payoffs), Cut(p.How))).ToList(),
            Math.Clamp(dto.Lands, 0, 40),
            (dto.Notes ?? []).Take(MaxNotes)
                .Select(n => new CardNote(Cut(n.Name), (n.Roles ?? []).Where(Roles.All.Contains).Distinct().ToList(), Cut(n.Why)))
                .Where(n => n.Name.Length > 0)
                .ToList());
    }

    public static ChangeDto ToChange(DeckChange change, IReadOnlyDictionary<int, int> owned) => new(
        Card(change.Card),
        change.Copies,
        owned.GetValueOrDefault(change.Card.Id),
        change.Craft,
        RarityKey(change.CraftRarity),
        change.Out.Select(o => new DeckCardDto(o.Card.Name, o.Copies)).ToList(),
        change.Roles,
        change.Why);

    public static DesignDto ToDesign(DesignedDeck deck, Format? format, IReadOnlyDictionary<int, int> owned) => new(
        deck.Plan.Name,
        Colors.ToCode(deck.Colors),
        format is { } f ? Formats.Key(f) : null,
        deck.Cards.Select(x => new DeckCardDto(x.Card.Name, x.Copies)).ToList(),
        ToPlan(deck.Plan),
        deck.Crafted.Select(c => ToChange(c, owned)).ToList(),
        deck.FirstChecks.Count > 0,
        deck.Fixes,
        deck.Dropped,
        DateTime.UtcNow);

    public static ChangesDto ToChanges(DeckChanges changes, IReadOnlyDictionary<int, int> owned) => new(
        ToPlan(changes.Plan),
        Colors.ToCode(changes.Colors),
        changes.Changes.Select(c => ToChange(c, owned)).ToList(),
        changes.Free,
        changes.Dropped,
        DateTime.UtcNow);

    public static IdeasDto ToIdeas(IReadOnlyList<DeckIdea> ideas) => new(
        ideas.Select(i => new DeckIdeaDto(i.Name, Colors.ToCode(i.Colors), i.Pace, i.Pitch, i.KeyCards, i.Request)).ToList(),
        DateTime.UtcNow);

    public static CardRefDto Card(Card card) => new(
        card.Name,
        card.ManaCostText,
        card.TypeLine,
        CardImages.Url(card),
        CardImages.Url(card, "normal"),
        card.HasBackFace ? CardImages.Url(card, "normal", back: true) : null);

    /// <summary>"common", "uncommon", "rare" or "mythic" (special printings count as mythic).</summary>
    public static string RarityKey(Rarity rarity) => rarity switch
    {
        Rarity.Common => "common",
        Rarity.Uncommon => "uncommon",
        Rarity.Rare => "rare",
        _ => "mythic",
    };
}
