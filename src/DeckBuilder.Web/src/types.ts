// Wire shapes of DeckBuilder.Api (see src/DeckBuilder.Contracts), camelCase as System.Text.Json writes them.

export interface StatusDto {
  indexReady: boolean;
  indexError?: string | null;
  indexVersion: string;
  scryfallUpdatedAt: string;
  cardCount: number;
  providers: string[];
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
}

export interface CardSearchResult {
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
