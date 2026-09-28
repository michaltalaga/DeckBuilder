// Wire shapes of DeckBuilder.Api (see src/DeckBuilder.Contracts), camelCase as System.Text.Json writes them.

export interface StatusDto {
  indexReady: boolean;
  indexError?: string | null;
  indexVersion: string;
  scryfallUpdatedAt: string;
  cardCount: number;
  providers: string[];
  /** Whether Claude (the Claude Code CLI) is set up on the server: the guide and the review of improvements. */
  ai?: boolean;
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
  format?: string | null;
  lang?: string | null;
  eager?: number | null;
  collectionIds?: string[] | null;
}

export interface BuildRequest {
  text?: string | null;
  provider?: string | null;
  format?: string | null;
  lang?: string | null;
  unitId: string;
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

export interface ComponentsDto {
  engine: number;
  payoff: number;
  fuel: number;
  support: number;
  depth: number;
  mana: number;
}

export interface RankedUnitDto {
  id: string;
  archetypeId: string;
  name: string;
  description: string;
  colors: string;
  score: number;
  passesGate: boolean;
  failures: string[];
  components: ComponentsDto;
  /** What a buildable deck is built from, e.g. "19 Vampires · 5 payoffs · also Lifegain"; empty otherwise. */
  summary: string;
  /** Names of a buildable deck's nonbasic cards; null otherwise. */
  cards: string[] | null;
}

export interface WarningDto {
  kind: string;
  text: string;
}

export interface TagDto {
  name: string;
  provenance: string;
}

export interface EntryDto {
  name: string;
  copies: number;
  owned: number;
  manaCost: string;
  typeLine: string;
  role: string;
  reason: string;
  picks: string[];
  tags: TagDto[];
  image?: string | null;
  imageLarge?: string | null;
  imageBack?: string | null;
  /** The wildcard crafting a copy takes on MTG Arena: common, uncommon, rare or mythic. */
  rarity?: string;
}

export interface BasicDto {
  color: string;
  name: string;
  count: number;
}

export interface SourceDto {
  color: string;
  count: number;
}

export interface QuotaDto {
  label: string;
  have: number;
  min: number;
}

export interface ExportDto {
  moxfield: string;
  archidekt: string;
  /** For MTG Arena's deck import: a "Deck" line, then "4 Name" lines without sets. */
  arena: string;
}

export interface DeckDto {
  id: string;
  name: string;
  description: string;
  colors: string;
  feasibility: number;
  coherence: number;
  /** 0-100: how much the cards work together; the ranking order. */
  synergy: number;
  /** Average number of other cards in the deck each nonland card works with. */
  linksPerCard: number;
  summary: string;
  totalCards: number;
  landCount: number;
  averageMv: number;
  highlights: string[];
  warnings: WarningDto[];
  components: ComponentsDto;
  creatures: EntryDto[];
  spells: EntryDto[];
  lands: EntryDto[];
  basics: BasicDto[];
  curve: number[];
  curveTarget: number[];
  sources: SourceDto[];
  quotas: QuotaDto[];
  export: ExportDto;
}

export interface AnalyzeResponse {
  indexVersion: string;
  lang: string;
  parsed: ParsedInfo;
  report: ReportDto;
  ranked: RankedUnitDto[];
  decks: Record<string, DeckDto>;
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

// One deck as a card list: changed and saved decks, the guide and improvements (DeckToolsContracts.cs).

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

export interface EvaluateRequest extends DeckSource {
  format?: string | null;
  lang?: string | null;
  unitId: string;
  cards: DeckCardDto[];
}

export interface ResolveDeckRequest extends EvaluateRequest {
  additions: DeckCardDto[];
  keep?: string[] | null;
}

/** Suggested cards to size again for the deck as it is now, each on its own, within the wildcards left. */
export interface SwapsRequest extends EvaluateRequest {
  additions: { id: string; name: string; copies: number }[];
  budget: WildcardsDto;
  keep?: string[] | null;
}

/** The suggested cards that can still come in (same ids), each with the copies it replaces. */
export interface SwapsResponse {
  additions: AdditionDto[];
}

export interface DeckStatsDto {
  synergy: number;
  linksPerCard: number;
  averageMv: number;
  totalCards: number;
}

export interface WildcardsDto {
  common: number;
  uncommon: number;
  rare: number;
  mythic: number;
}

export interface ResolveDeckResponse {
  cards: DeckCardDto[];
  cuts: DeckCardDto[];
  stats: DeckStatsDto;
  crafts: WildcardsDto;
}

/** What the server says about a Claude answer: ready, running (poll the job), none cached, or why it cannot be written. */
export type AiStatus = 'ready' | 'running' | 'none' | 'signin' | 'unavailable' | 'limit' | 'off' | 'failed';

export interface GuideRequest {
  format?: string | null;
  lang?: string | null;
  unitId: string;
  cards: DeckCardDto[];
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

export interface ImproveRequest extends DeckSource {
  format?: string | null;
  lang?: string | null;
  unitId: string;
  cards: DeckCardDto[];
  budget: WildcardsDto;
  maxChanges: number;
  review?: boolean;
  /** Cards never to cut (a built deck's pinned cards). */
  keep?: string[] | null;
}

export interface CardRefDto {
  name: string;
  manaCost: string;
  typeLine: string;
  image?: string | null;
  imageLarge?: string | null;
  imageBack?: string | null;
}

export interface AdditionDto {
  id: string;
  /** synergy | mana */
  kind: string;
  card: CardRefDto;
  copies: number;
  owned: number;
  craft: number;
  rarity: string;
  links: number;
  synergyGain: number;
  sourceGain: number;
  tapped: boolean;
  reason: string;
  /** What the engine cuts for this addition made on its own. */
  cuts: DeckCardDto[];
}

export interface ReviewPickDto {
  addition: AdditionDto;
  why: string;
}

export interface ReviewDto {
  summary: string;
  picks: ReviewPickDto[];
  /** Deck cards Claude asked never to cut. */
  keep: string[];
  flags: ReviewPickDto[];
  createdAt: string;
  /** Cards Claude named that cannot go into the deck at all (unknown, other colors, not legal, not on Arena and over budget). */
  dropped?: string[] | null;
  /** Cards Claude named that did not fit with its picks (budget, card count), as they could come in alone. */
  others?: ReviewPickDto[] | null;
}

export interface ImproveResponse {
  synergy: number;
  /** Each addition as it could be made on its own. */
  additions: AdditionDto[];
  /** The engine's choice: menu additions (same ids) as they fit together, some with fewer copies. */
  plan: AdditionDto[];
  reviewStatus: AiStatus;
  review?: ReviewDto | null;
  jobId?: string | null;
  error?: string | null;
}

export interface AiJobDto {
  status: 'running' | 'done' | 'failed';
  kind: string;
  guide?: GuideDto | null;
  review?: ReviewDto | null;
  error?: string | null;
}

export interface SavedDeckDto {
  unitId: string;
  name: string;
  colors: string;
  format?: string | null;
  cards: DeckCardDto[];
  updatedAt: string;
}

/** A deck the user builds card by card: picked colors on top of the cards' own, the chosen cards, the pinned ones. */
export interface CustomDeckDto {
  id: string;
  name: string;
  colors: string;
  /** The format the deck is built for; null for no legality limit. */
  format?: string | null;
  cards: DeckCardDto[];
  pinned: string[];
  updatedAt: string;
}

export interface SaveCustomDeckRequest {
  name: string;
  colors?: string | null;
  format?: string | null;
  cards?: DeckCardDto[] | null;
  pinned?: string[] | null;
}

/** What a pasted deck list became: the deck, the sideboard left out of it, and the lines that name no card. */
export interface ImportDeckResponse {
  deck: CustomDeckDto;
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
}
