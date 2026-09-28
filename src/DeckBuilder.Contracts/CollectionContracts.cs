namespace DeckBuilder.Contracts;

// Collections are piles of owned cards kept per account: a built deck, a binder, a trade box.
// Cards are stored by canonical name and quantity; the deck engine can run over any set of collections.

public sealed record CollectionSummary(Guid Id, string Name, string Kind, int CardCount, int CopyCount, DateTime UpdatedAt);

/// <summary>
/// Copies of one card in a collection, with what the collection views need to filter, sort and show it.
/// Colors is the color identity in WUBRG order ("C" when colorless); Group is the type the card is listed under
/// (creature, land, planeswalker, battle, instant, sorcery, artifact, enchantment or other).
/// </summary>
public sealed record CollectionCardDto(
    int Id,
    string Name,
    int Quantity,
    string ManaCost,
    string TypeLine,
    string Colors,
    int ManaValue,
    string Group,
    string? Image,
    string? ImageLarge,
    string? ImageBack);

public sealed record CollectionDetail(Guid Id, string Name, string Kind, int CardCount, int CopyCount, DateTime UpdatedAt, IReadOnlyList<CollectionCardDto> Cards);

/// <summary>Creates or renames a collection. Kind: deck, binder, trade, wishlist or other.</summary>
public sealed record SaveCollectionRequest(string Name, string? Kind);

/// <summary>Imports an export, a pasted list or the compact Arena JSON. Mode "replace" (default) or "merge".</summary>
public sealed record ImportRequest(string Text, string? Provider, string? Mode);

public sealed record ImportResult(ParsedInfo Parsed, ReportDto Report, CollectionDetail Collection);

/// <summary>Adds copies of a card found by name (exact, card face or a close spelling).</summary>
public sealed record AddCardRequest(string Name, int Quantity);

/// <summary>Sets the copies of a card already in the collection; zero removes it.</summary>
public sealed record SetQuantityRequest(int Quantity);

/// <summary>Moves copies of a card to another collection of the same account.</summary>
public sealed record MoveCardRequest(Guid TargetId, int Quantity);

/// <summary>The card after a change (null once it left the collection) and the collection's new counts.</summary>
public sealed record CardChangeResult(CollectionCardDto? Card, CollectionSummary Collection);

public sealed record MoveCardResult(CardChangeResult From, CardChangeResult To);

/// <summary>A card of the index, for the add-by-name search.</summary>
/// <summary>Owned is the copies the user has, when the search was limited to their own cards.</summary>
public sealed record CardHitDto(string Name, string ManaCost, string TypeLine, string? Image, int? Owned = null);

/// <summary>One page of search hits and how many cards matched in all.</summary>
public sealed record CardSearchResult(IReadOnlyList<CardHitDto> Cards, int Total);

/// <summary>Copies of a card in one collection.</summary>
public sealed record CardPlaceDto(Guid CollectionId, string CollectionName, string Kind, int Quantity);

/// <summary>A card the user owns, with every collection that holds copies of it.</summary>
public sealed record OwnedCardDto(string Name, string? Image, int Quantity, IReadOnlyList<CardPlaceDto> Places);

public sealed record FindCardsResult(IReadOnlyList<OwnedCardDto> Cards);
