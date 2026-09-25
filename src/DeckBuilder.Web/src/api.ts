import type {
  AnalyzeRequest,
  AnalyzeResponse,
  ArenaCollectionResponse,
  BuildRequest,
  CardChangeResult,
  CardHit,
  CardSearchResult,
  CollectionDetail,
  CollectionSummary,
  DeckDto,
  FindCardsResult,
  ImportMode,
  ImportResult,
  MoveCardResult,
  OwnedCard,
  StatusDto,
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
export async function searchCards(query: string, limit = 8): Promise<CardHit[]> {
  try {
    const result = await getJson<CardSearchResult>(`/api/cards/search?q=${encodeURIComponent(query)}&limit=${limit}`);
    return result.cards;
  } catch {
    return [];
  }
}
