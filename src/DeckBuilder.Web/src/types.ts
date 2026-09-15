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
  text: string;
  provider?: string | null;
  format?: string | null;
  lang?: string | null;
  eager?: number | null;
}

export interface BuildRequest {
  text: string;
  provider?: string | null;
  format?: string | null;
  lang?: string | null;
  unitId: string;
}

export interface ArenaInfo {
  snapshot: boolean;
  snapshotCards: number;
  decks: number;
  cardPools: number;
  deckNames: string[];
}

export interface ParsedInfo {
  providerId: string;
  providerName: string;
  arena?: ArenaInfo | null;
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
}

export interface DeckDto {
  id: string;
  name: string;
  description: string;
  colors: string;
  feasibility: number;
  coherence: number;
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

export interface ArenaParseResponse {
  text: string;
  info: ArenaInfo;
  cards: number;
}
