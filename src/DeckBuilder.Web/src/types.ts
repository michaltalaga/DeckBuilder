// Wire shapes of DeckBuilder.Api (see src/DeckBuilder.Contracts), camelCase as System.Text.Json writes them.

export interface StatusDto {
  indexReady: boolean;
  indexError?: string | null;
  indexVersion: string;
  scryfallUpdatedAt: string;
  cardCount: number;
  providers: string[];
  /** Whether Claude (the Claude Code CLI) is set up on the server: building, suggesting and the guide. */
  ai?: boolean;
  /** The server building its card index because it started without one (first start). */
  build?: IndexBuildDto | null;
}

/** Downloading Scryfall's card data (bytes so far of the total), then building the index; error when it failed. */
export interface IndexBuildDto {
  step: 'download' | 'build';
  bytes: number;
  totalBytes: number;
  error?: string | null;
}

export interface UserInfo {
  id: string;
  name: string;
  email?: string | null;
  avatarUrl?: string | null;
  provider: string;
}

export interface AnalyzeRequest {
  text?: string | null;
  provider?: string | null;
  lang?: string | null;
  collectionIds?: string[] | null;
}

export interface ParsedInfo {
  providerId: string;
  providerName: string;
}

export interface FuzzyDto {
  line: number;
  rawName: string;
  cardName: string;
  distance: number;
}

export interface UnmatchedDto {
  line: number;
  name: string;
  quantity: number;
  suggestion?: string | null;
}

export interface ExcludedDto {
  line: number;
  name: string;
  quantity: number;
  reason: string;
}

export interface ReportDto {
  totalRows: number;
  matchedRows: number;
  matchedCards: number;
  matchedCopies: number;
  fuzzy: FuzzyDto[];
  unmatched: UnmatchedDto[];
  excluded: ExcludedDto[];
}

export interface WarningDto {
  kind: string;
  text: string;
}

/** One card of a deck: its copies and the ones owned (the rest are crafted; every basic land counts as owned), its roles in the deck and why it is there. */
export interface EntryDto {
  name: string;
  copies: number;
  owned: number;
  manaCost: string;
  typeLine: string;
  /** engine, threat, interaction, early, card-advantage, ramp, protection; from the deck's plan. */
  roles: string[];
  why: string;
  image?: string | null;
  imageLarge?: string | null;
  imageBack?: string | null;
  /** The wildcard crafting a copy takes on MTG Arena: common, uncommon, rare or mythic. */
  rarity?: string;
}

export interface SourceDto {
  color: string;
  count: number;
}

export interface ExportDto {
  moxfield: string;
  archidekt: string;
  /** For MTG Arena's deck import: a "Deck" line, then "4 Name" lines without sets. */
  arena: string;
}

/** A deck list as the app sees it: cards grouped, the curve of its spells (0-5+), sources per color, role counts and checks. */
export interface DeckDto {
  colors: string;
  totalCards: number;
  landCount: number;
  averageMv: number;
  interaction: number;
  early: number;
  warnings: WarningDto[];
  creatures: EntryDto[];
  spells: EntryDto[];
  /** Every land in the list's order, basics among them. */
  lands: EntryDto[];
  curve: number[];
  sources: SourceDto[];
  export: ExportDto;
}

/** What the cards of the source matched. */
export interface AnalyzeResponse {
  indexVersion: string;
  lang: string;
  parsed: ParsedInfo;
  report: ReportDto;
  error?: string | null;
}

/** The collection of the MTG Arena client running on the server's machine, as the compact Arena JSON. */
export interface ArenaCollectionResponse {
  text: string;
  cards: number;
  copies: number;
}

// Collections: piles of owned cards kept per account.

export type CollectionKind = 'deck' | 'binder' | 'trade' | 'wishlist' | 'other';

export const collectionKinds: CollectionKind[] = ['deck', 'binder', 'trade', 'wishlist', 'other'];

export interface CollectionSummary {
  id: string;
  name: string;
  kind: string;
  cardCount: number;
  copyCount: number;
  updatedAt: string;
}

export interface CollectionCard {
  id: number;
  name: string;
  quantity: number;
  manaCost: string;
  typeLine: string;
  /** Color identity in WUBRG order, "C" when colorless. */
  colors: string;
  manaValue: number;
  /** The type the card is listed under: one of cardGroups (see collection.ts). */
  group: string;
  image?: string | null;
  imageLarge?: string | null;
  imageBack?: string | null;
}

export interface CollectionDetail extends CollectionSummary {
  cards: CollectionCard[];
}

export type ImportMode = 'replace' | 'merge';

export interface ImportResult {
  parsed: ParsedInfo;
  report: ReportDto;
  collection: CollectionDetail;
}

/** The card after a change (absent once it left the collection) and the collection's new counts. */
export interface CardChangeResult {
  card?: CollectionCard | null;
  collection: CollectionSummary;
}

export interface MoveCardResult {
  from: CardChangeResult;
  to: CardChangeResult;
}

export interface CardHit {
  name: string;
  manaCost: string;
  typeLine: string;
  image?: string | null;
  /** Copies the user owns, when the search was limited to their own cards. */
  owned?: number | null;
}

export interface CardSearchResult {
  /** How many cards matched, of which cards holds one page. */
  total: number;
  cards: CardHit[];
}

export interface CardPlace {
  collectionId: string;
  collectionName: string;
  kind: string;
  quantity: number;
}

/** A card the user owns and every collection holding copies of it. */
export interface OwnedCard {
  name: string;
  image?: string | null;
  quantity: number;
  places: CardPlace[];
}

export interface FindCardsResult {
  cards: OwnedCard[];
}

// Decks built and changed by Claude, the guide, and the decks a user keeps (DeckToolsContracts.cs).

/** Copies of one card of a deck list, by exact card name; basic lands are listed like any card. */
export interface DeckCardDto {
  name: string;
  copies: number;
}

/** Where the owned copies come from, as for the analysis. */
export interface DeckSource {
  text?: string | null;
  provider?: string | null;
  collectionIds?: string[] | null;
}

export interface WildcardsDto {
  common: number;
  uncommon: number;
  rare: number;
  mythic: number;
}

/** What the server says about a Claude answer: ready, running (poll the job), none cached, or why it cannot be written. */
export type AiStatus = 'ready' | 'running' | 'none' | 'signin' | 'unavailable' | 'limit' | 'failed';

/** A package of a deck's engine: the cards that make something happen and the ones that pay it off, by name. */
export interface EnginePackageDto {
  name: string;
  enablers: string[];
  payoffs: string[];
  how: string;
}

export interface CardNoteDto {
  name: string;
  roles: string[];
  why: string;
}

/** Claude's plan for a deck, kept with it: every later suggestion starts from it. */
export interface DeckPlanDto {
  name: string;
  /** aggro, midrange, control or combo */
  pace: string;
  plan: string;
  engine: EnginePackageDto[];
  lands: number;
  notes: CardNoteDto[];
}

export interface BuildDeckRequest extends DeckSource {
  request?: string | null;
  format?: string | null;
  /** WUBRG letters; empty lets Claude choose. */
  colors?: string | null;
  budget?: WildcardsDto | null;
  lang?: string | null;
  refresh?: boolean;
}

export interface CardRefDto {
  name: string;
  manaCost: string;
  typeLine: string;
  image?: string | null;
  imageLarge?: string | null;
  imageBack?: string | null;
}

/** One change: copies of a card brought in (some crafted) in place of the copies taken out (none while the deck has free slots). */
export interface ChangeDto {
  card: CardRefDto;
  copies: number;
  owned: number;
  craft: number;
  rarity: string;
  out: DeckCardDto[];
  roles: string[];
  why: string;
}

/** The deck Claude built: its 60 cards and plan, the crafting swaps made, and what the app fixed. */
export interface DesignDto {
  name: string;
  colors: string;
  format?: string | null;
  cards: DeckCardDto[];
  plan: DeckPlanDto;
  crafted: ChangeDto[];
  revised: boolean;
  fixes: string[];
  dropped: string[];
  createdAt: string;
}

export interface DesignResponse {
  status: AiStatus;
  design?: DesignDto | null;
  jobId?: string | null;
  error?: string | null;
}

export interface SuggestRequest extends DeckSource {
  format?: string | null;
  lang?: string | null;
  colors?: string | null;
  cards: DeckCardDto[];
  pinned?: string[] | null;
  plan?: DeckPlanDto | null;
  budget?: WildcardsDto | null;
  maxCopies: number;
  request?: string | null;
  refresh?: boolean;
  /** The earlier rounds of these suggestions the player commented on, oldest first: Claude revises the last one as the comments ask. */
  rounds?: SuggestRoundDto[] | null;
}

/** A change of a round of suggestions: whether the player made it, and their comment on it. */
export interface CommentedChangeDto {
  card: string;
  copies: number;
  out: DeckCardDto[];
  made: boolean;
  comment?: string | null;
}

/** A round of suggestions the player commented on: its changes, and their comment on all of them. */
export interface SuggestRoundDto {
  changes: CommentedChangeDto[];
  comment?: string | null;
}

/** The changes in Claude's order, every one checked, and the deck's plan as it will be after them. */
export interface ChangesDto {
  plan: DeckPlanDto;
  colors: string;
  changes: ChangeDto[];
  /** Slots the deck had free. */
  free: number;
  dropped: string[];
  createdAt: string;
}

export interface ChangesResponse {
  status: AiStatus;
  changes?: ChangesDto | null;
  jobId?: string | null;
  error?: string | null;
}

export interface IdeasRequest extends DeckSource {
  format?: string | null;
  colors?: string | null;
  lang?: string | null;
  refresh?: boolean;
}

/** A deck the collection supports: picking it builds the request in its colors. */
export interface DeckIdeaDto {
  name: string;
  colors: string;
  pace: string;
  pitch: string;
  keyCards: string[];
  request: string;
}

export interface IdeasDto {
  ideas: DeckIdeaDto[];
  createdAt: string;
}

export interface IdeasResponse {
  status: AiStatus;
  ideas?: IdeasDto | null;
  jobId?: string | null;
  error?: string | null;
}

export interface GuideRequest {
  format?: string | null;
  lang?: string | null;
  cards: DeckCardDto[];
  plan?: DeckPlanDto | null;
  cachedOnly?: boolean;
  refresh?: boolean;
}

/** Texts refer to cards as [[Card Name]]. */
export interface GuideDto {
  plan: string;
  pace: string;
  keyCards: { card: string; text: string }[];
  synergies: { cards: string[]; text: string }[];
  keep: string[];
  mulligan: string[];
  turns: { when: string; text: string }[];
  tips: string[];
  watchOut: string[];
  createdAt: string;
}

export interface GuideResponse {
  status: AiStatus;
  guide?: GuideDto | null;
  jobId?: string | null;
  error?: string | null;
}

/**
 * A message of a conversation about a deck (Ask), as kept with the deck; texts refer to cards as [[Card Name]]. Claude's carries the
 * changes it proposed, checked against `deck` (the deck's cards then), and the ones the player made, by index in the order made. A
 * player's message waiting for its reply carries the deck it asks about and the job writing the reply.
 */
export interface ChatMessageDto {
  role: 'player' | 'claude';
  text: string;
  at: string;
  changes?: ChangeDto[] | null;
  /** Slots the deck had free. */
  free?: number;
  /** Changes the checks refused, with why. */
  dropped?: string[] | null;
  deck?: DeckCardDto[] | null;
  applied?: number[] | null;
  job?: string | null;
}

export interface DeckChatDto {
  messages: ChatMessageDto[];
}

/** Ask: the player's message about a deck with the conversation so far; the deck as for Suggest. */
export interface DeckChatRequest extends DeckSource {
  format?: string | null;
  lang?: string | null;
  colors?: string | null;
  cards: DeckCardDto[];
  pinned?: string[] | null;
  plan?: DeckPlanDto | null;
  conversation?: ChatMessageDto[] | null;
  message: string;
}

/** Claude's reply: its text and the changes it proposes, every one checked; none is made. */
export interface ChatReplyDto {
  text: string;
  changes: ChangeDto[];
  free: number;
  dropped: string[];
  createdAt: string;
}

export interface ChatResponse {
  status: AiStatus;
  reply?: ChatReplyDto | null;
  jobId?: string | null;
  error?: string | null;
}

export interface AiJobDto {
  status: 'running' | 'done' | 'failed';
  kind: string;
  guide?: GuideDto | null;
  design?: DesignDto | null;
  changes?: ChangesDto | null;
  ideas?: IdeasDto | null;
  chat?: ChatReplyDto | null;
  error?: string | null;
}

/** A deck the user keeps: picked colors on top of the cards' own, its cards (lands too), the pinned ones, and Claude's plan for it. */
export interface CustomDeckDto {
  id: string;
  name: string;
  colors: string;
  /** The format the deck is built for; null for no legality limit. */
  format?: string | null;
  cards: DeckCardDto[];
  pinned: string[];
  updatedAt: string;
  plan?: DeckPlanDto | null;
}

export interface SaveCustomDeckRequest {
  name: string;
  colors?: string | null;
  format?: string | null;
  cards?: DeckCardDto[] | null;
  pinned?: string[] | null;
  plan?: DeckPlanDto | null;
}

/** A pasted deck list read: its cards, the sideboard set apart, its name if it has one, and the lines that name no card. */
export interface ParsedDeckDto {
  name?: string | null;
  cards: DeckCardDto[];
  sideboard: DeckCardDto[];
  unmatched: UnmatchedDto[];
}

export interface CompleteDeckRequest extends DeckSource {
  format?: string | null;
  lang?: string | null;
  colors?: string | null;
  cards?: DeckCardDto[] | null;
  /** False keeps the deck to the cards chosen; the mana base is added when the player asks for it. */
  lands?: boolean | null;
  /** The lands the mana base fills the deck to; the plan's, or the curve's, when absent. */
  landCount?: number | null;
  plan?: DeckPlanDto | null;
}
