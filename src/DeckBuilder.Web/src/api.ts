import type {
  AnalyzeRequest,
  AnalyzeResponse,
  ArenaParseResponse,
  BuildRequest,
  CardSearchResult,
  CollectionCard,
  CollectionDetail,
  CollectionSummary,
  DeckDto,
  ImportMode,
  ImportResult,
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

/** Streams Player.log files to the API; only the compact JSON comes back. */
export async function parseArenaLogs(files: File[]): Promise<ArenaParseResponse> {
  const form = new FormData();
  for (const file of files) form.append('files', file, file.name);
  const response = await fetch('/api/arena/parse', { method: 'POST', headers: xhr, body: form, credentials: 'same-origin' });
  if (!response.ok) throw new ApiError(response.status, await problemTitle(response));
  return (await response.json()) as ArenaParseResponse;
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

export function createCollection(name: string, kind: string): Promise<CollectionDetail> {
  return send<CollectionDetail>('POST', '/api/collections', { name, kind });
}

export async function getCollection(id: string): Promise<CollectionDetail | null> {
  try {
    return await getJson<CollectionDetail>(`/api/collections/${encodeURIComponent(id)}`);
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return null;
    throw e;
  }
}

export function updateCollection(id: string, name: string, kind: string): Promise<CollectionDetail> {
  return send<CollectionDetail>('PUT', `/api/collections/${encodeURIComponent(id)}`, { name, kind });
}

export function deleteCollection(id: string): Promise<void> {
  return send<void>('DELETE', `/api/collections/${encodeURIComponent(id)}`);
}

/** Throws ApiError with the parse error code as message (422) when the text is not a collection. */
export function importIntoCollection(id: string, text: string, provider: string | null, mode: ImportMode): Promise<ImportResult> {
  return send<ImportResult>('POST', `/api/collections/${encodeURIComponent(id)}/import`, { text, provider, mode });
}

/** Null when the card was removed (quantity 0); throws ApiError('unknown-card') for names the index does not know. */
export function setCard(id: string, name: string, quantity: number): Promise<CollectionCard | null> {
  return send<CollectionCard | null>('PUT', `/api/collections/${encodeURIComponent(id)}/cards`, { name, quantity });
}

export function removeCard(id: string, cardId: number): Promise<void> {
  return send<void>('DELETE', `/api/collections/${encodeURIComponent(id)}/cards/${cardId}`);
}

export async function searchCards(query: string, limit = 8): Promise<string[]> {
  try {
    const result = await getJson<CardSearchResult>(`/api/cards/search?q=${encodeURIComponent(query)}&limit=${limit}`);
    return result.names;
  } catch {
    return [];
  }
}
