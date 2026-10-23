namespace DeckBuilder.Contracts;

// The browser sends the collection text it got from the user (an export, a pasted list or the compact Arena JSON), or the ids of a
// signed-in user's stored collections; the API matches the cards and reports what it found. Decks are built from the same source.

/// <summary>
/// The cards to look up: either collection text (<paramref name="Provider"/> forces a format such as "arena" or "text"; null detects it)
/// or, for a signed-in user, the ids of stored collections whose cards are added up.
/// </summary>
public sealed record AnalyzeRequest(string? Text, string? Provider, string? Lang, IReadOnlyList<Guid>? CollectionIds = null);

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

/// <summary>A problem the app's checks find in a deck: <paramref name="Kind"/> as DeckBuilder.Core.Design.CheckKind in lower case.</summary>
public sealed record WarningDto(string Kind, string Text);

/// <summary>
/// One card of a deck: its copies and the copies owned (the rest are crafted on MTG Arena with <paramref name="Rarity"/> wildcards,
/// "common" … "mythic"), its roles in the deck and why it is there, from the deck's plan. Image URLs point at Scryfall's CDN.
/// </summary>
public sealed record EntryDto(
    string Name,
    int Copies,
    int Owned,
    string ManaCost,
    string TypeLine,
    IReadOnlyList<string> Roles,
    string Why,
    string? Image,
    string? ImageLarge,
    string? ImageBack,
    string Rarity = "");

public sealed record BasicDto(string Color, string Name, int Count);

public sealed record SourceDto(string Color, int Count);

public sealed record ExportDto(string Moxfield, string Archidekt, string Arena);

/// <summary>
/// A deck list as the app sees it: its cards grouped (creatures, other spells, nonbasic lands, basics), the curve of its spells by mana
/// value 0-5+, the lands making each of its colors, the copies of interaction and early plays by the roles of its plan, and the checks.
/// </summary>
public sealed record DeckDto(
    string Colors,
    int TotalCards,
    int LandCount,
    double AverageMv,
    int Interaction,
    int Early,
    IReadOnlyList<WarningDto> Warnings,
    IReadOnlyList<EntryDto> Creatures,
    IReadOnlyList<EntryDto> Spells,
    IReadOnlyList<EntryDto> Lands,
    IReadOnlyList<BasicDto> Basics,
    int[] Curve,
    IReadOnlyList<SourceDto> Sources,
    ExportDto Export);

/// <summary>
/// What the cards of the source matched: the counts, and the rows matched by a close spelling, matching nothing, or left out.
/// <paramref name="Error"/> is a parse error code ("empty", "unknown-format", "arena-empty", …); the report is empty then.
/// </summary>
public sealed record AnalyzeResponse(string IndexVersion, string Lang, ParsedInfo Parsed, ReportDto Report, string? Error);

/// <summary>The collection of the MTG Arena client running on the server’s machine, as the compact Arena JSON the app reads like any other collection text.</summary>
public sealed record ArenaCollectionResponse(string Text, int Cards, int Copies);
