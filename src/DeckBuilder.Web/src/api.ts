import type {
  AiJobDto,
  AnalyzeRequest,
  AnalyzeResponse,
  ArenaCollectionResponse,
  BuildRequest,
  CardChangeResult,
  CardSearchResult,
  CollectionDetail,
  CollectionSummary,
  CompleteDeckRequest,
  CustomDeckDto,
  DeckCardDto,
  DeckDto,
  EvaluateRequest,
  FindCardsResult,
  GuideRequest,
  GuideResponse,
  ImportDeckResponse,
  ImportMode,
  ImportResult,
  ImproveRequest,
  ImproveResponse,
  MoveCardResult,
  OwnedCard,
  ResolveDeckRequest,
  ResolveDeckResponse,
  SaveCustomDeckRequest,
  SavedDeckDto,
  StatusDto,
  SwapsRequest,
  SwapsResponse,
  UserInfo,
} from './types';

/** The header the API requires on every POST, PUT and DELETE as its cross-site request forgery guard. */
const xhr = { 'X-Requested-With': 'XMLHttpRequest' };

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    message: string,
  ) {
    super(message);
  }
}

async function problemTitle(response: Response): Promise<string> {
  try {
    const body = (await response.json()) as { title?: string };
    if (body && typeof body.title === 'string') return body.title;
  } catch {
    // not a problem document
  }
  return `${response.status} ${response.statusText}`;
}

async function send<T>(method: string, path: string, body?: unknown): Promise<T> {
  const response = await fetch(path, {
    method,
    headers: body === undefined ? xhr : { ...xhr, 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
    credentials: 'same-origin',
  });
  if (!response.ok) throw new ApiError(response.status, await problemTitle(response));
  if (response.status === 204) return null as T;
  return (await response.json()) as T;
}

async function getJson<T>(path: string): Promise<T> {
  const response = await fetch(path, { cache: 'no-store', credentials: 'same-origin' });
  if (!response.ok) throw new ApiError(response.status, await problemTitle(response));
  return (await response.json()) as T;
}

export async function getStatus(): Promise<StatusDto | null> {
  try {
    return await getJson<StatusDto>('/api/status');
  } catch {
    return null;
  }
}

export async function getMe(): Promise<UserInfo | null> {
  try {
    const response = await fetch('/api/me', { cache: 'no-store', credentials: 'same-origin' });
    if (response.status !== 200) return null;
    return (await response.json()) as UserInfo;
  } catch {
    return null;
  }
}

export function analyze(request: AnalyzeRequest): Promise<AnalyzeResponse> {
  return send<AnalyzeResponse>('POST', '/api/decks/analyze', request);
}

/** Null when the deck cannot be built (the unit is unknown or fails its gate). */
export async function buildDeck(request: BuildRequest): Promise<DeckDto | null> {
  try {
    return await send<DeckDto>('POST', '/api/decks/build', request);
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return null;
    throw e;
  }
}

/** The deck of an explicit card list (a changed or saved deck), with owned copies from the source. */
export function evaluateDeck(request: EvaluateRequest): Promise<DeckDto> {
  return send<DeckDto>('POST', '/api/decks/evaluate', request);
}

/** The list with cards added: the engine picks the cuts. */
export function resolveDeck(request: ResolveDeckRequest): Promise<ResolveDeckResponse> {
  return send<ResolveDeckResponse>('POST', '/api/decks/resolve', request);
}

/** The suggestions sized again for the deck as it is now: what each one replaces if it is the next change made. */
export function sizeSwaps(request: SwapsRequest): Promise<SwapsResponse> {
  return send<SwapsResponse>('POST', '/api/decks/swaps', request);
}

/** The guide to playing a deck list: cached, being written (poll the job) or why it cannot be written. */
export function deckGuide(request: GuideRequest): Promise<GuideResponse> {
  return send<GuideResponse>('POST', '/api/decks/guide', request);
}

/** Suggested additions within a wildcard budget, and Claude's review of them. */
export function improveDeck(request: ImproveRequest): Promise<ImproveResponse> {
  return send<ImproveResponse>('POST', '/api/decks/improve', request);
}

/** A Claude job; null once the server forgot it (restarted). */
export async function aiJob(id: string): Promise<AiJobDto | null> {
  try {
    return await getJson<AiJobDto>(`/api/ai/jobs/${encodeURIComponent(id)}`);
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return null;
    throw e;
  }
}

export function listSavedDecks(lang: string): Promise<SavedDeckDto[]> {
  return getJson<SavedDeckDto[]>(`/api/saved-decks?lang=${encodeURIComponent(lang)}`);
}

export function saveDeck(unitId: string, format: string | null, cards: DeckCardDto[], lang: string): Promise<SavedDeckDto> {
  return send<SavedDeckDto>('PUT', `/api/saved-decks/${encodeURIComponent(unitId)}?lang=${encodeURIComponent(lang)}`, { format, cards });
}

/** The chosen cards of a deck built card by card, completed with a mana base; the deck's id is its unit (custom-WB). */
export function completeDeck(request: CompleteDeckRequest): Promise<DeckDto> {
  return send<DeckDto>('POST', '/api/decks/complete', request);
}

export function listCustomDecks(): Promise<CustomDeckDto[]> {
  return getJson<CustomDeckDto[]>('/api/custom-decks');
}

export function createCustomDeck(request: SaveCustomDeckRequest): Promise<CustomDeckDto> {
  return send<CustomDeckDto>('POST', '/api/custom-decks', request);
}

/** Keeps a pasted deck list (MTG Arena, Moxfield, Archidekt) as a deck of one's own; throws ApiError 422 'empty' or 'no-cards'. */
export function importCustomDeck(text: string, name: string, into: string | null = null): Promise<ImportDeckResponse> {
  return send<ImportDeckResponse>('POST', '/api/custom-decks/import', { text, name, into });
}

export function updateCustomDeck(id: string, request: SaveCustomDeckRequest): Promise<CustomDeckDto> {
  return send<CustomDeckDto>('PUT', `/api/custom-decks/${encodeURIComponent(id)}`, request);
}

export function deleteCustomDeck(id: string): Promise<void> {
  return send<void>('DELETE', `/api/custom-decks/${encodeURIComponent(id)}`);
}

export function deleteSavedDeck(unitId: string): Promise<void> {
  return send<void>('DELETE', `/api/saved-decks/${encodeURIComponent(unitId)}`);
}

/** The collection of MTG Arena running on this machine; throws ApiError 422 with a code ('arena-not-running', …) when it cannot be read. */
export function readArenaCollection(): Promise<ArenaCollectionResponse> {
  return send<ArenaCollectionResponse>('GET', '/api/arena/collection');
}

export async function logout(): Promise<void> {
  try {
    await fetch('/auth/logout', { method: 'POST', headers: xhr, credentials: 'same-origin' });
  } catch {
    // the cookie may already be gone; the client forgets the user either way
  }
}

export function loginUrl(provider: string, returnUrl: string): string {
  return `/auth/login/${encodeURIComponent(provider)}?returnUrl=${encodeURIComponent(returnUrl)}`;
}

// Collections (signed-in users only; the API answers 401 otherwise).

export function listCollections(): Promise<CollectionSummary[]> {
  return getJson<CollectionSummary[]>('/api/collections');
}

export function createCollection(name: string, kind: string): Promise<CollectionSummary> {
  return send<CollectionSummary>('POST', '/api/collections', { name, kind });
}

export async function getCollection(id: string): Promise<CollectionDetail | null> {
  try {
    return await getJson<CollectionDetail>(`/api/collections/${encodeURIComponent(id)}`);
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return null;
    throw e;
  }
}

export function updateCollection(id: string, name: string, kind: string): Promise<CollectionSummary> {
  return send<CollectionSummary>('PUT', `/api/collections/${encodeURIComponent(id)}`, { name, kind });
}

export function deleteCollection(id: string): Promise<void> {
  return send<void>('DELETE', `/api/collections/${encodeURIComponent(id)}`);
}

/** Throws ApiError with the parse error code as message (422) when the text is not a collection. */
export function importIntoCollection(id: string, text: string, provider: string | null, mode: ImportMode): Promise<ImportResult> {
  return send<ImportResult>('POST', `/api/collections/${encodeURIComponent(id)}/import`, { text, provider, mode });
}

/** Replaces the collection's cards with the MTG Arena collection; errors as in readArenaCollection. */
export function syncCollectionFromArena(id: string): Promise<ImportResult> {
  return send<ImportResult>('POST', `/api/collections/${encodeURIComponent(id)}/arena`);
}

/** Adds copies of a card by name; throws ApiError 422 ('unknown-card') for names the index does not know. */
export function addCard(id: string, name: string, quantity: number): Promise<CardChangeResult> {
  return send<CardChangeResult>('POST', `/api/collections/${encodeURIComponent(id)}/cards`, { name, quantity });
}

/** Sets the copies of a card in the collection; 0 removes it. */
export function setCardQuantity(id: string, cardId: number, quantity: number): Promise<CardChangeResult> {
  return send<CardChangeResult>('PUT', `/api/collections/${encodeURIComponent(id)}/cards/${cardId}`, { quantity });
}

export function removeCard(id: string, cardId: number): Promise<CardChangeResult> {
  return send<CardChangeResult>('DELETE', `/api/collections/${encodeURIComponent(id)}/cards/${cardId}`);
}

export function moveCard(id: string, cardId: number, targetId: string, quantity: number): Promise<MoveCardResult> {
  return send<MoveCardResult>('POST', `/api/collections/${encodeURIComponent(id)}/cards/${cardId}/move`, { targetId, quantity });
}

/** Where the user's cards whose name contains the query are. */
export async function findCards(query: string): Promise<OwnedCard[]> {
  const result = await getJson<FindCardsResult>(`/api/collections/find?q=${encodeURIComponent(query)}`);
  return result.cards;
}

/** Cards of the index by name: starting with the query first, then by word, then containing it. */
/** One page of cards of the whole index, or only the signed-in user's own cards (with the copies they have). */
export async function searchCards(query: string, options: { limit?: number; offset?: number; owned?: boolean; format?: string | null } = {}): Promise<CardSearchResult> {
  const { limit = 20, offset = 0, owned = false, format = null } = options;
  const parts = `q=${encodeURIComponent(query)}&limit=${limit}${offset > 0 ? `&offset=${offset}` : ''}${owned ? '&owned=true' : ''}${format ? `&format=${encodeURIComponent(format)}` : ''}`;
  try {
    return await getJson<CardSearchResult>(`/api/cards/search?${parts}`);
  } catch {
    return { cards: [], total: 0 };
  }
}
