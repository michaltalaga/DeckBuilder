namespace DeckBuilder.Contracts;

// The deck engine runs on the API: the browser sends the collection text it got from the user (an export,
// a pasted list or the compact Arena JSON) and receives the match report, the ranked archetypes and the
// built decks with explanations already worded in the requested language.

/// <summary>
/// The cards to analyse: either collection text (<paramref name="Provider"/> forces a format such as "arena" or "text";
/// null detects it) or, for a signed-in user, the ids of stored collections whose cards are added up.
/// </summary>
public sealed record AnalyzeRequest(string? Text, string? Provider, string? Format, string? Lang, int? Eager, IReadOnlyList<Guid>? CollectionIds = null);

/// <summary>Builds one deck that the analysis did not build eagerly. Same source and options as the analysis.</summary>
public sealed record BuildRequest(string? Text, string? Provider, string? Format, string? Lang, string UnitId, IReadOnlyList<Guid>? CollectionIds = null);

public sealed record ParsedInfo(string ProviderId, string ProviderName);

public sealed record FuzzyDto(int Line, string RawName, string CardName, int Distance);

public sealed record UnmatchedDto(int Line, string Name, int Quantity, string? Suggestion);

public sealed record ExcludedDto(int Line, string Name, int Quantity, string Reason);

public sealed record ReportDto(
    int TotalRows,
    int MatchedRows,
    int MatchedCards,
    int MatchedCopies,
    IReadOnlyList<FuzzyDto> Fuzzy,
    IReadOnlyList<UnmatchedDto> Unmatched,
    IReadOnlyList<ExcludedDto> Excluded);

public sealed record ComponentsDto(double Engine, double Payoff, double Fuel, double Support, double Depth, double Mana);

/// <summary>
/// One theme in one color combination: <paramref name="Score"/> is its deck's synergy when buildable, else its feasibility.
/// <paramref name="Summary"/> says what the deck is built from; <paramref name="Cards"/> names its nonbasic cards (for finding decks by card).
/// </summary>
public sealed record RankedUnitDto(
    string Id,
    string ArchetypeId,
    string Name,
    string Description,
    string Colors,
    double Score,
    bool PassesGate,
    IReadOnlyList<string> Failures,
    ComponentsDto Components,
    string Summary = "",
    IReadOnlyList<string>? Cards = null);

public sealed record WarningDto(string Kind, string Text);

public sealed record TagDto(string Name, string Provenance);

/// <summary>
/// One card of a deck with the reasons it was picked. Image URLs point at Scryfall's CDN. <paramref name="Rarity"/> is the wildcard
/// crafting a copy takes on MTG Arena ("common" … "mythic").
/// </summary>
public sealed record EntryDto(
    string Name,
    int Copies,
    int Owned,
    string ManaCost,
    string TypeLine,
    string Role,
    string Reason,
    IReadOnlyList<string> Picks,
    IReadOnlyList<TagDto> Tags,
    string? Image,
    string? ImageLarge,
    string? ImageBack,
    string Rarity = "");

public sealed record BasicDto(string Color, string Name, int Count);

public sealed record SourceDto(string Color, int Count);

public sealed record QuotaDto(string Label, int Have, int Min);

public sealed record ExportDto(string Moxfield, string Archidekt, string Arena);

public sealed record DeckDto(
    string Id,
    string Name,
    string Description,
    string Colors,
    double Feasibility,
    double Coherence,
    double Synergy,
    double LinksPerCard,
    string Summary,
    int TotalCards,
    int LandCount,
    double AverageMv,
    IReadOnlyList<string> Highlights,
    IReadOnlyList<WarningDto> Warnings,
    ComponentsDto Components,
    IReadOnlyList<EntryDto> Creatures,
    IReadOnlyList<EntryDto> Spells,
    IReadOnlyList<EntryDto> Lands,
    IReadOnlyList<BasicDto> Basics,
    int[] Curve,
    int[] CurveTarget,
    IReadOnlyList<SourceDto> Sources,
    IReadOnlyList<QuotaDto> Quotas,
    ExportDto Export);

/// <summary><paramref name="Error"/> is a parse error code ("empty", "unknown-format", "arena-empty", …); everything else is empty then.</summary>
public sealed record AnalyzeResponse(
    string IndexVersion,
    string Lang,
    ParsedInfo Parsed,
    ReportDto Report,
    IReadOnlyList<RankedUnitDto> Ranked,
    IReadOnlyDictionary<string, DeckDto> Decks,
    string? Error);

/// <summary>The collection of the MTG Arena client running on the server’s machine, as the compact Arena JSON the app analyses like any other collection text.</summary>
public sealed record ArenaCollectionResponse(string Text, int Cards, int Copies);
