namespace DeckBuilder.Contracts;

// Collections are piles of owned cards kept per account: a built deck, a binder, a trade box.
// Cards are stored by canonical name and quantity; the deck engine can run over any set of collections.

public sealed record CollectionSummary(Guid Id, string Name, string Kind, int CardCount, int CopyCount, DateTime UpdatedAt);

public sealed record CollectionCardDto(int Id, string Name, int Quantity, string? Image);

public sealed record CollectionDetail(Guid Id, string Name, string Kind, int CardCount, int CopyCount, DateTime UpdatedAt, IReadOnlyList<CollectionCardDto> Cards);

/// <summary>Creates or renames a collection. Kind: deck, binder, trade, wishlist or other.</summary>
public sealed record SaveCollectionRequest(string Name, string? Kind);

/// <summary>Imports an export, a pasted list or the compact Arena JSON. Mode "replace" (default) or "merge".</summary>
public sealed record ImportRequest(string Text, string? Provider, string? Mode);

public sealed record ImportResult(ParsedInfo Parsed, ReportDto Report, CollectionDetail Collection);

/// <summary>Sets the copies of one card by name; zero removes it.</summary>
public sealed record SetCardRequest(string Name, int Quantity);

public sealed record CardSearchResult(IReadOnlyList<string> Names);
