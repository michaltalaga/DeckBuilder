namespace DeckBuilder.Contracts;

// Working with one deck as a card list: evaluating a changed list, the "How to play" guide and "Improve this deck"
// (both written by Claude on the server), and the decks a signed-in user saved.

/// <summary>Copies of one card of a deck list, by exact card name; basic lands are listed like any card.</summary>
public sealed record DeckCardDto(string Name, int Copies);

/// <summary>The deck of an explicit list for a theme unit, with owned copies from the source (as in <see cref="BuildRequest"/>).</summary>
public sealed record EvaluateRequest(
    string? Text,
    string? Provider,
    string? Format,
    string? Lang,
    string UnitId,
    IReadOnlyList<DeckCardDto> Cards,
    IReadOnlyList<Guid>? CollectionIds = null);

/// <summary>The headline numbers of a deck list (the before/after bar of Improve).</summary>
public sealed record DeckStatsDto(double Synergy, double LinksPerCard, double AverageMv, int TotalCards);

/// <summary>
/// A deck list with cards added, in order: the engine cuts what they replace (spells: the copies working with the fewest cards, keeping
/// the deck's minimums; lands: basics). <paramref name="Keep"/> names cards never to cut.
/// </summary>
public sealed record ResolveDeckRequest(
    string? Text,
    string? Provider,
    string? Format,
    string? Lang,
    string UnitId,
    IReadOnlyList<DeckCardDto> Cards,
    IReadOnlyList<DeckCardDto> Additions,
    IReadOnlyList<string>? Keep = null,
    IReadOnlyList<Guid>? CollectionIds = null);

/// <summary>The new list, the copies cut, its numbers and the wildcards crafting the new copies takes.</summary>
public sealed record ResolveDeckResponse(IReadOnlyList<DeckCardDto> Cards, IReadOnlyList<DeckCardDto> Cuts, DeckStatsDto Stats, WildcardsDto Crafts);

/// <summary>A suggested card to size again: its id among the suggestions, its name and the copies suggested.</summary>
public sealed record SwapCardDto(string Id, string Name, int Copies);

/// <summary>
/// Suggested cards sized again for the deck list as it is now, each on its own: the copies that fit <paramref name="Budget"/> (the
/// wildcards left) and the copies each one replaces, so any of them can be made next. <paramref name="Keep"/> names cards never to cut.
/// </summary>
public sealed record SwapsRequest(
    string? Text,
    string? Provider,
    string? Format,
    string? Lang,
    string UnitId,
    IReadOnlyList<DeckCardDto> Cards,
    IReadOnlyList<SwapCardDto> Additions,
    WildcardsDto Budget,
    IReadOnlyList<string>? Keep = null,
    IReadOnlyList<Guid>? CollectionIds = null);

/// <summary>The suggested cards that can still come in, in the order asked (same ids); the others are left out.</summary>
public sealed record SwapsResponse(IReadOnlyList<AdditionDto> Additions);

/// <summary>
/// The guide to a deck list. <paramref name="CachedOnly"/> only looks for one written before; <paramref name="Refresh"/> writes a new one
/// even when one exists.
/// </summary>
public sealed record GuideRequest(string? Format, string? Lang, string UnitId, IReadOnlyList<DeckCardDto> Cards, bool CachedOnly = false, bool Refresh = false);

/// <summary>A card named in a guide and what to do with it. Texts refer to cards as [[Card Name]].</summary>
public sealed record GuideCardDto(string Card, string Text);

public sealed record GuideSynergyDto(IReadOnlyList<string> Cards, string Text);

public sealed record GuideTurnDto(string When, string Text);

public sealed record GuideDto(
    string Plan,
    string Pace,
    IReadOnlyList<GuideCardDto> KeyCards,
    IReadOnlyList<GuideSynergyDto> Synergies,
    IReadOnlyList<string> Keep,
    IReadOnlyList<string> Mulligan,
    IReadOnlyList<GuideTurnDto> Turns,
    IReadOnlyList<string> Tips,
    IReadOnlyList<string> WatchOut,
    DateTime CreatedAt);

/// <summary>
/// <paramref name="Status"/>: "ready" (<paramref name="Guide"/> is set), "running" (poll <paramref name="JobId"/>), "none" (nothing cached),
/// "signin" (writing one needs a signed-in user), "unavailable" (Claude is not set up on the server), "limit" (daily limit reached).
/// </summary>
public sealed record GuideResponse(string Status, GuideDto? Guide = null, string? JobId = null, string? Error = null);

public sealed record WildcardsDto(int Common, int Uncommon, int Rare, int Mythic);

/// <summary>Suggestions for a deck list: at most <paramref name="MaxChanges"/> card copies changed, crafting within <paramref name="Budget"/>.</summary>
public sealed record ImproveRequest(
    string? Text,
    string? Provider,
    string? Format,
    string? Lang,
    string UnitId,
    IReadOnlyList<DeckCardDto> Cards,
    WildcardsDto Budget,
    int MaxChanges,
    IReadOnlyList<Guid>? CollectionIds = null,
    bool Review = true,
    IReadOnlyList<string>? Keep = null);

public sealed record CardRefDto(string Name, string ManaCost, string TypeLine, string? Image, string? ImageLarge, string? ImageBack);

/// <summary>
/// One suggested addition. <paramref name="Kind"/>: "synergy" or "mana". <paramref name="Owned"/> copies of the card are in the collection,
/// <paramref name="Craft"/> need <paramref name="Rarity"/> wildcards. <paramref name="Links"/> other cards one copy works with afterwards;
/// <paramref name="SynergyGain"/> is the deck's synergy change on its 0-100 scale. <paramref name="Cuts"/> are the copies it replaces when
/// made on its own.
/// </summary>
public sealed record AdditionDto(
    string Id,
    string Kind,
    CardRefDto Card,
    int Copies,
    int Owned,
    int Craft,
    string Rarity,
    int Links,
    double SynergyGain,
    int SourceGain,
    bool Tapped,
    string Reason,
    IReadOnlyList<DeckCardDto> Cuts);

/// <summary>An addition Claude chose (as it fits with the ones before it) or flagged, with its words.</summary>
public sealed record ReviewPickDto(AdditionDto Addition, string Why);

/// <summary>
/// Claude's review: the additions to make in order, cards of the deck never to cut (<paramref name="Keep"/>), and flags. For a deck built
/// card by card Claude may also name cards the engine did not list: they come as picks too (ids n1, n2, …); the ones that did not fit
/// with the picks (budget, card count) as <paramref name="Others"/>, sized as they could come in alone; and the names that cannot go into
/// the deck at all (unknown, other colors, not legal, not on Arena and over budget) as <paramref name="Dropped"/>.
/// </summary>
public sealed record ReviewDto(
    string Summary,
    IReadOnlyList<ReviewPickDto> Picks,
    IReadOnlyList<string> Keep,
    IReadOnlyList<ReviewPickDto> Flags,
    DateTime CreatedAt,
    IReadOnlyList<string>? Dropped = null,
    IReadOnlyList<ReviewPickDto>? Others = null);

/// <summary>
/// The engine's menu of additions (each as it could be made on its own) and its own plan (menu additions as they fit together, same ids),
/// and Claude's review: <paramref name="ReviewStatus"/> as <see cref="GuideResponse.Status"/>, plus "off" when no review was asked for.
/// </summary>
public sealed record ImproveResponse(
    double Synergy,
    IReadOnlyList<AdditionDto> Additions,
    IReadOnlyList<AdditionDto> Plan,
    string ReviewStatus,
    ReviewDto? Review = null,
    string? JobId = null,
    string? Error = null);

/// <summary>A Claude job: "running", "done" (with its guide or review) or "failed".</summary>
public sealed record AiJobDto(string Status, string Kind, GuideDto? Guide = null, ReviewDto? Review = null, string? Error = null);

/// <summary>A deck the user changed and kept: the unit it belongs to and its full list.</summary>
public sealed record SavedDeckDto(string UnitId, string Name, string Colors, string? Format, IReadOnlyList<DeckCardDto> Cards, DateTime UpdatedAt);

public sealed record SaveDeckRequest(string? Format, IReadOnlyList<DeckCardDto> Cards);

/// <summary>
/// A deck the user builds card by card: <paramref name="Colors"/> are picked on top of the cards' own, <paramref name="Cards"/> are the
/// chosen cards (the engine adds the mana base), <paramref name="Pinned"/> names cards suggestions never cut.
/// </summary>
/// <summary>Format is the one the deck is built for ("standard", "modern", …); null or empty means no legality limit.</summary>
public sealed record CustomDeckDto(Guid Id, string Name, string Colors, string? Format, IReadOnlyList<DeckCardDto> Cards, IReadOnlyList<string> Pinned, DateTime UpdatedAt);

public sealed record SaveCustomDeckRequest(string Name, string? Colors, IReadOnlyList<DeckCardDto>? Cards, IReadOnlyList<string>? Pinned, string? Format = null);

/// <summary>
/// A deck list pasted from MTG Arena, Moxfield or Archidekt ("4 Opt (FDN) 512" lines) to keep as a deck of one's own.
/// <paramref name="Name"/> names it when the list itself does not; <paramref name="Into"/> replaces the cards of that deck instead of keeping a new one.
/// </summary>
public sealed record ImportDeckRequest(string? Text, string? Name = null, Guid? Into = null);

/// <summary>
/// The deck the pasted list became, with what did not go into it: <paramref name="Sideboard"/> is the sideboard the list had
/// (a deck of one's own has none) and <paramref name="Unmatched"/> the lines that name no card this app knows.
/// </summary>
public sealed record ImportDeckResponse(CustomDeckDto Deck, IReadOnlyList<DeckCardDto> Sideboard, IReadOnlyList<UnmatchedDto> Unmatched);

/// <summary>
/// The chosen cards of a deck built card by card, completed with a mana base (owned lands of its colors, then basics) → the deck,
/// whose id is its unit ("custom-WB") for the guide and suggestions. Owned copies come from the source, as for the analysis.
/// </summary>
public sealed record CompleteDeckRequest(
    string? Text,
    string? Provider,
    string? Format,
    string? Lang,
    string? Colors,
    IReadOnlyList<DeckCardDto>? Cards,
    IReadOnlyList<Guid>? CollectionIds = null,
    // False leaves the deck as the cards chosen: the player asks for a mana base when they want one.
    bool? Lands = null);
