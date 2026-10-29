namespace DeckBuilder.Contracts;

// Decks built and changed by Claude from the player's own cards (Build, Suggest, Improve, What can I build?), the guide to playing a
// deck, conversations about a deck (Ask), and the decks a signed-in user keeps. The cards a request may use come from the source, as in
// the analysis: collection text, or the signed-in user's stored collections.

/// <summary>Copies of one card of a deck list, by exact card name; basic lands are listed like any card.</summary>
public sealed record DeckCardDto(string Name, int Copies);

public sealed record WildcardsDto(int Common, int Uncommon, int Rare, int Mythic);

/// <summary>A package of a deck's engine: the cards that make something happen, the cards that pay it off (names), and how.</summary>
public sealed record EnginePackageDto(string Name, IReadOnlyList<string> Enablers, IReadOnlyList<string> Payoffs, string How);

/// <summary>What one card does in a deck: its roles (engine, threat, interaction, early, card-advantage, ramp, protection) and why it is there.</summary>
public sealed record CardNoteDto(string Name, IReadOnlyList<string> Roles, string Why);

/// <summary>
/// Claude's plan for a deck, kept with it: its name, pace (aggro, midrange, control or combo), how it wins, its engine, how many lands
/// it plays and a note on each card. Every later suggestion for the deck starts from it.
/// </summary>
public sealed record DeckPlanDto(string Name, string Pace, string Plan, IReadOnlyList<EnginePackageDto> Engine, int Lands, IReadOnlyList<CardNoteDto> Notes);

/// <summary>
/// Build: a deck from a request in the player's own words, from the cards of the source. <paramref name="Colors"/> (WUBRG letters) and
/// <paramref name="Format"/> are left to Claude when empty; with a <paramref name="Budget"/>, Claude may swap in cards to craft.
/// <paramref name="Refresh"/> builds again even when the same request was answered before.
/// </summary>
public sealed record BuildDeckRequest(
    string? Text,
    string? Provider,
    string? Request,
    string? Format,
    string? Colors,
    WildcardsDto? Budget,
    string? Lang,
    IReadOnlyList<Guid>? CollectionIds = null,
    bool Refresh = false);

/// <summary>
/// One change to a deck: <paramref name="Copies"/> copies of <paramref name="Card"/> brought in (the player owns <paramref name="Owned"/>;
/// <paramref name="Craft"/> are crafted with <paramref name="Rarity"/> wildcards) in place of <paramref name="Out"/>, empty while the
/// deck has free slots.
/// </summary>
public sealed record ChangeDto(CardRefDto Card, int Copies, int Owned, int Craft, string Rarity, IReadOnlyList<DeckCardDto> Out, IReadOnlyList<string> Roles, string Why);

/// <summary>
/// The deck Claude built: its 60 cards and plan. <paramref name="Crafted"/> are the crafting swaps made to the deck of owned cards,
/// <paramref name="Revised"/> says the checks sent Claude's first deck back once, <paramref name="Fixes"/> what the app changed to keep
/// to the rules, <paramref name="Dropped"/> card names Claude gave that the card data ruled out.
/// </summary>
public sealed record DesignDto(
    string Name,
    string Colors,
    string? Format,
    IReadOnlyList<DeckCardDto> Cards,
    DeckPlanDto Plan,
    IReadOnlyList<ChangeDto> Crafted,
    bool Revised,
    IReadOnlyList<string> Fixes,
    IReadOnlyList<string> Dropped,
    DateTime CreatedAt);

/// <summary>
/// <paramref name="Status"/>: "ready" (the answer is set), "running" (poll <paramref name="JobId"/>), "signin" (Claude needs a signed-in
/// user), "unavailable" (Claude is not set up on the server), "limit" (daily limit reached) or "failed" (<paramref name="Error"/>).
/// </summary>
public sealed record DesignResponse(string Status, DesignDto? Design = null, string? JobId = null, string? Error = null);

/// <summary>
/// Suggest and Improve: the next cards for a deck so far, or swaps for a full one. <paramref name="Pinned"/> stay; <paramref name="Plan"/>
/// is the deck's plan (none: Claude writes one); at most <paramref name="MaxCopies"/> copies come in; with a <paramref name="Budget"/>
/// cards the player does not own may be crafted. <paramref name="Request"/> is what the player wants changed, in their words.
/// <paramref name="Rounds"/> are the earlier rounds of these suggestions the player commented on, oldest first: Claude revises the last
/// one as the comments ask, for the deck as it is now.
/// </summary>
public sealed record SuggestRequest(
    string? Text,
    string? Provider,
    string? Format,
    string? Lang,
    string? Colors,
    IReadOnlyList<DeckCardDto> Cards,
    IReadOnlyList<string>? Pinned,
    DeckPlanDto? Plan,
    WildcardsDto? Budget,
    int MaxCopies,
    string? Request = null,
    IReadOnlyList<Guid>? CollectionIds = null,
    bool Refresh = false,
    IReadOnlyList<SuggestRoundDto>? Rounds = null);

/// <summary>
/// A round of suggestions the player commented on: its changes, each with whether the player made it and their comment on it, and their
/// <paramref name="Comment"/> on all of them.
/// </summary>
public sealed record SuggestRoundDto(IReadOnlyList<CommentedChangeDto> Changes, string? Comment = null);

/// <summary><paramref name="Copies"/> of <paramref name="Card"/> brought in for <paramref name="Out"/>: whether the player made the change, and their comment on it.</summary>
public sealed record CommentedChangeDto(string Card, int Copies, IReadOnlyList<DeckCardDto> Out, bool Made, string? Comment = null);

/// <summary>The changes in Claude's order, every one checked; the deck's plan as it will be after them; <paramref name="Free"/> slots the deck had.</summary>
public sealed record ChangesDto(DeckPlanDto Plan, string Colors, IReadOnlyList<ChangeDto> Changes, int Free, IReadOnlyList<string> Dropped, DateTime CreatedAt);

public sealed record ChangesResponse(string Status, ChangesDto? Changes = null, string? JobId = null, string? Error = null);

/// <summary>What can I build? Deck ideas from the whole collection of the source, in the format and colors given (none: any).</summary>
public sealed record IdeasRequest(string? Text, string? Provider, string? Format, string? Colors, string? Lang, IReadOnlyList<Guid>? CollectionIds = null, bool Refresh = false);

/// <summary>A deck the collection supports: picking it builds <paramref name="Request"/> in <paramref name="Colors"/>.</summary>
public sealed record DeckIdeaDto(string Name, string Colors, string Pace, string Pitch, IReadOnlyList<string> KeyCards, string Request);

public sealed record IdeasDto(IReadOnlyList<DeckIdeaDto> Ideas, DateTime CreatedAt);

public sealed record IdeasResponse(string Status, IdeasDto? Ideas = null, string? JobId = null, string? Error = null);

/// <summary>
/// The guide to a deck list. <paramref name="CachedOnly"/> only looks for one written before; <paramref name="Refresh"/> writes a new one
/// even when one exists.
/// </summary>
public sealed record GuideRequest(string? Format, string? Lang, IReadOnlyList<DeckCardDto> Cards, DeckPlanDto? Plan = null, bool CachedOnly = false, bool Refresh = false);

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

/// <summary><paramref name="Status"/> as in <see cref="DesignResponse"/>, plus "none" (nothing cached).</summary>
public sealed record GuideResponse(string Status, GuideDto? Guide = null, string? JobId = null, string? Error = null);

public sealed record CardRefDto(string Name, string ManaCost, string TypeLine, string? Image, string? ImageLarge, string? ImageBack);

/// <summary>
/// A message of a conversation about a deck (Ask), as the app keeps it: the player's (<paramref name="Role"/> "player") or Claude's
/// ("claude"); texts refer to cards as [[Card Name]]. Claude's carries the changes it proposed, checked against <paramref name="Deck"/>
/// (the deck's cards then, which had <paramref name="Free"/> free slots), the changes the checks refused and the ones the player made
/// (<paramref name="Applied"/>, by index, in the order made). A player's message waiting for its reply carries the deck it asks about
/// and the job writing the reply.
/// </summary>
public sealed record ChatMessageDto(
    string Role,
    string Text,
    DateTime At,
    IReadOnlyList<ChangeDto>? Changes = null,
    int Free = 0,
    IReadOnlyList<string>? Dropped = null,
    IReadOnlyList<DeckCardDto>? Deck = null,
    IReadOnlyList<int>? Applied = null,
    string? Job = null);

/// <summary>Who wrote a message of a conversation about a deck.</summary>
public static class ChatRoles
{
    public const string Player = "player";
    public const string Claude = "claude";
}

/// <summary>The conversation about a deck the user keeps, oldest message first.</summary>
public sealed record DeckChatDto(IReadOnlyList<ChatMessageDto> Messages);

/// <summary>
/// Ask: the player's <paramref name="Message"/> about a deck, with the conversation so far (oldest first, as kept). The deck as for
/// Suggest: its cards, pinned cards, plan, colors and format; the source gives the player's other cards that may join it (none without
/// one). Nothing changes: the reply proposes changes for the player to make.
/// </summary>
public sealed record DeckChatRequest(
    string? Text,
    string? Provider,
    string? Format,
    string? Lang,
    string? Colors,
    IReadOnlyList<DeckCardDto> Cards,
    IReadOnlyList<string>? Pinned,
    DeckPlanDto? Plan,
    IReadOnlyList<ChatMessageDto>? Conversation,
    string? Message,
    IReadOnlyList<Guid>? CollectionIds = null);

/// <summary>
/// Claude's reply: its text (cards as [[Card Name]]) and the changes it proposes, every one checked as Suggest's are (none when it only
/// answers); <paramref name="Free"/> slots the deck had, <paramref name="Dropped"/> the changes the checks refused, with why.
/// </summary>
public sealed record ChatReplyDto(string Text, IReadOnlyList<ChangeDto> Changes, int Free, IReadOnlyList<string> Dropped, DateTime CreatedAt);

public sealed record ChatResponse(string Status, ChatReplyDto? Reply = null, string? JobId = null, string? Error = null);

/// <summary>A Claude job: "running", "done" (with the answer of its kind: guide, design, changes, ideas or chat) or "failed".</summary>
public sealed record AiJobDto(string Status, string Kind, GuideDto? Guide = null, DesignDto? Design = null, ChangesDto? Changes = null, IdeasDto? Ideas = null, string? Error = null,
    ChatReplyDto? Chat = null);

/// <summary>
/// A deck the user keeps: <paramref name="Colors"/> are picked on top of the cards' own, <paramref name="Cards"/> are its cards (lands
/// too), <paramref name="Pinned"/> names cards suggestions never take out, <paramref name="Format"/> is the one it is built for (none: no
/// legality limit) and <paramref name="Plan"/> is Claude's plan for it (none for a deck started by hand until Claude writes one).
/// </summary>
public sealed record CustomDeckDto(Guid Id, string Name, string Colors, string? Format, IReadOnlyList<DeckCardDto> Cards, IReadOnlyList<string> Pinned, DateTime UpdatedAt, DeckPlanDto? Plan = null);

public sealed record SaveCustomDeckRequest(string Name, string? Colors, IReadOnlyList<DeckCardDto>? Cards, IReadOnlyList<string>? Pinned, string? Format = null, DeckPlanDto? Plan = null);

/// <summary>A deck list pasted from MTG Arena, Moxfield or Archidekt ("4 Opt (FDN) 512" lines), to read without keeping it.</summary>
public sealed record ParseDeckRequest(string? Text);

/// <summary>
/// The cards of a pasted deck list (the sideboard set apart) with the name the list gives, if any, and the lines that name no card this
/// app knows. Nothing is kept: the app makes it a deck, or the cards of one.
/// </summary>
public sealed record ParsedDeckDto(string? Name, IReadOnlyList<DeckCardDto> Cards, IReadOnlyList<DeckCardDto> Sideboard, IReadOnlyList<UnmatchedDto> Unmatched);

/// <summary>
/// A deck list with what the source owns of it (cards not owned are the ones to craft), its curve, mana sources and checks; only with
/// <paramref name="Lands"/> true, a mana base fills it to the land count first (<paramref name="LandCount"/>, or the curve's): the
/// player's lands of its colors, then basics, added to the lands the list has. <paramref name="Plan"/> gives the cards their roles.
/// </summary>
public sealed record CompleteDeckRequest(
    string? Text,
    string? Provider,
    string? Format,
    string? Lang,
    string? Colors,
    IReadOnlyList<DeckCardDto>? Cards,
    IReadOnlyList<Guid>? CollectionIds = null,
    bool? Lands = null,
    int? LandCount = null,
    DeckPlanDto? Plan = null);
