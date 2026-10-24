using System.Text.Json.Serialization;
using DeckBuilder.Core.Index;

namespace DeckBuilder.Contracts;

// Status, account and the card lookup: export rows in, the matching cards (a self-contained slice of the card index) out.

public sealed record StatusDto(
    bool IndexReady,
    string? IndexError,
    string IndexVersion,
    string ScryfallUpdatedAt,
    int CardCount,
    IReadOnlyList<string> Providers,
    bool Ai = false,
    IndexBuildDto? Build = null);

/// <summary>
/// The build of the card index the server runs when it starts without one: its step ("download", then "build"), the bytes of
/// Scryfall's card data received so far and their total size, and the error when it failed (then it can be started again).
/// </summary>
public sealed record IndexBuildDto(string Step, long Bytes, long TotalBytes, string? Error = null);

public sealed record UserInfo(string Id, string Name, string? Email, string? AvatarUrl, string Provider);

public sealed record ProvidersResponse(IReadOnlyList<string> Providers);

/// <summary>One parsed line of a collection export. Rows from MTG Arena carry the Arena card id (grpId) and no name.</summary>
public sealed record ResolveRow(int Line, string Name, int Quantity, string? Set, string? Number, string? ScryfallId, int Finish, int? ArenaId = null);

public sealed record ResolveRequest(IReadOnlyList<ResolveRow> Rows);

/// <summary>A matched export line, pointing at a card of the returned slice (local id).</summary>
public sealed record MatchedRow(int Line, int CardId, int Quantity, int Method, string? PrintingId, string? Set, string? Number, int Finish);

public sealed record FuzzyRow(int Line, string RawName, int CardId, int Distance);

public sealed record UnmatchedRow(int Line, string Name, int Quantity, string? Suggestion, int Distance);

public sealed record ExcludedRow(int Line, string Name, int Quantity, string Reason);

/// <summary>Cards of the collection as a self-contained index slice (local ids 0..n-1, basics always included).</summary>
public sealed record ResolveResponse(
    string IndexVersion,
    IndexDocument Cards,
    string[] PrintingIds,
    IReadOnlyList<MatchedRow> Matched,
    IReadOnlyList<FuzzyRow> Fuzzy,
    IReadOnlyList<UnmatchedRow> Unmatched,
    IReadOnlyList<ExcludedRow> Excluded);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(StatusDto))]
[JsonSerializable(typeof(UserInfo))]
[JsonSerializable(typeof(ProvidersResponse))]
[JsonSerializable(typeof(ResolveRequest))]
[JsonSerializable(typeof(ResolveResponse))]
[JsonSerializable(typeof(AnalyzeRequest))]
[JsonSerializable(typeof(AnalyzeResponse))]
[JsonSerializable(typeof(DeckDto))]
[JsonSerializable(typeof(ArenaCollectionResponse))]
[JsonSerializable(typeof(IReadOnlyList<CollectionSummary>))]
[JsonSerializable(typeof(CollectionSummary))]
[JsonSerializable(typeof(CollectionDetail))]
[JsonSerializable(typeof(CollectionCardDto))]
[JsonSerializable(typeof(SaveCollectionRequest))]
[JsonSerializable(typeof(ImportRequest))]
[JsonSerializable(typeof(ImportResult))]
[JsonSerializable(typeof(AddCardRequest))]
[JsonSerializable(typeof(SetQuantityRequest))]
[JsonSerializable(typeof(MoveCardRequest))]
[JsonSerializable(typeof(CardChangeResult))]
[JsonSerializable(typeof(MoveCardResult))]
[JsonSerializable(typeof(CardSearchResult))]
[JsonSerializable(typeof(FindCardsResult))]
[JsonSerializable(typeof(BuildDeckRequest))]
[JsonSerializable(typeof(DesignResponse))]
[JsonSerializable(typeof(DesignDto))]
[JsonSerializable(typeof(SuggestRequest))]
[JsonSerializable(typeof(ChangesResponse))]
[JsonSerializable(typeof(ChangesDto))]
[JsonSerializable(typeof(IdeasRequest))]
[JsonSerializable(typeof(IdeasResponse))]
[JsonSerializable(typeof(IdeasDto))]
[JsonSerializable(typeof(DeckPlanDto))]
[JsonSerializable(typeof(GuideRequest))]
[JsonSerializable(typeof(GuideResponse))]
[JsonSerializable(typeof(GuideDto))]
[JsonSerializable(typeof(DeckChatRequest))]
[JsonSerializable(typeof(ChatResponse))]
[JsonSerializable(typeof(ChatReplyDto))]
[JsonSerializable(typeof(DeckChatDto))]
[JsonSerializable(typeof(IReadOnlyList<ChatMessageDto>))]
[JsonSerializable(typeof(AiJobDto))]
[JsonSerializable(typeof(IReadOnlyList<DeckCardDto>))]
[JsonSerializable(typeof(IReadOnlyList<CustomDeckDto>))]
[JsonSerializable(typeof(CustomDeckDto))]
[JsonSerializable(typeof(SaveCustomDeckRequest))]
[JsonSerializable(typeof(ParseDeckRequest))]
[JsonSerializable(typeof(ParsedDeckDto))]
[JsonSerializable(typeof(CompleteDeckRequest))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
public partial class ContractsJsonContext : JsonSerializerContext
{
}
