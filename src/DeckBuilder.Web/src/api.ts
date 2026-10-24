import type {
  AiJobDto,
  AnalyzeRequest,
  AnalyzeResponse,
  ArenaCollectionResponse,
  BuildDeckRequest,
  CardChangeResult,
  CardSearchResult,
  ChangesResponse,
  ChatMessageDto,
  ChatResponse,
  CollectionDetail,
  CollectionSummary,
  CompleteDeckRequest,
  CustomDeckDto,
  DeckCardDto,
  DeckChatDto,
  DeckChatRequest,
  DeckDto,
  DeckSource,
  DesignResponse,
  FindCardsResult,
  GuideRequest,
  GuideResponse,
  IdeasRequest,
  IdeasResponse,
  ImportMode,
  IndexBuildDto,
  ImportResult,
  MoveCardResult,
  OwnedCard,
  ParsedDeckDto,
  SaveCustomDeckRequest,
  StatusDto,
  SuggestRequest,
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

/** Starts the server's build of the card index again after it failed. */
export function buildIndex(): Promise<IndexBuildDto> {
  return send<IndexBuildDto>('POST', '/api/index/build');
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

/** What the cards of the source match: the report the collection page shows; decks are built from the same source. */
export function analyze(request: AnalyzeRequest): Promise<AnalyzeResponse> {
  return send<AnalyzeResponse>('POST', '/api/decks/analyze', request);
}

/** Build: Claude designs a deck from the cards of the source; cached, being built (poll the job) or why Claude cannot be asked. */
export function buildDeck(request: BuildDeckRequest): Promise<DesignResponse> {
  return send<DesignResponse>('POST', '/api/decks/build', request);
}

/** Suggest and Improve: the next cards for a deck so far, or swaps for a full one. */
export function suggestCards(request: SuggestRequest): Promise<ChangesResponse> {
  return send<ChangesResponse>('POST', '/api/decks/suggest', request);
}

/** What can I build? Deck ideas from the whole collection of the source. */
export function deckIdeas(request: IdeasRequest): Promise<IdeasResponse> {
  return send<IdeasResponse>('POST', '/api/decks/ideas', request);
}

/** The guide to playing a deck list: cached, being written (poll the job) or why it cannot be written. */
export function deckGuide(request: GuideRequest): Promise<GuideResponse> {
  return send<GuideResponse>('POST', '/api/decks/guide', request);
}

/** Ask: Claude's reply to a message about a deck; kept for the same question, being written (poll the job) or why it cannot be. */
export function deckChat(request: DeckChatRequest): Promise<ChatResponse> {
  return send<ChatResponse>('POST', '/api/decks/chat', request);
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

/** A deck list as the app shows it, with owned copies from the source; `lands` fills it with a mana base first. */
export function completeDeck(request: CompleteDeckRequest): Promise<DeckDto> {
  return send<DeckDto>('POST', '/api/decks/complete', request);
}

/** Every card of the source with the copies the player has, counted as completeDeck counts them. */
export function ownedCopies(source: DeckSource): Promise<DeckCardDto[]> {
  return send<DeckCardDto[]>('POST', '/api/decks/owned', source);
}

/** Reads a pasted deck list (MTG Arena, Moxfield, Archidekt) without keeping it; throws ApiError 422 'empty' or 'no-cards'. */
export function parseDeck(text: string): Promise<ParsedDeckDto> {
  return send<ParsedDeckDto>('POST', '/api/decks/parse', { text });
}

export function listCustomDecks(): Promise<CustomDeckDto[]> {
  return getJson<CustomDeckDto[]>('/api/custom-decks');
}

export function createCustomDeck(request: SaveCustomDeckRequest): Promise<CustomDeckDto> {
  return send<CustomDeckDto>('POST', '/api/custom-decks', request);
}

export function updateCustomDeck(id: string, request: SaveCustomDeckRequest): Promise<CustomDeckDto> {
  return send<CustomDeckDto>('PUT', `/api/custom-decks/${encodeURIComponent(id)}`, request);
}

export function deleteCustomDeck(id: string): Promise<void> {
  return send<void>('DELETE', `/api/custom-decks/${encodeURIComponent(id)}`);
}

/** The conversation about a deck of the user's, oldest message first. */
export async function getDeckChat(id: string): Promise<ChatMessageDto[]> {
  return (await getJson<DeckChatDto>(`/api/custom-decks/${encodeURIComponent(id)}/chat`)).messages;
}

/** Keeps the conversation about a deck (none: a new one); returns the messages kept. */
export async function saveDeckChat(id: string, messages: ChatMessageDto[]): Promise<ChatMessageDto[]> {
  return (await send<DeckChatDto>('PUT', `/api/custom-decks/${encodeURIComponent(id)}/chat`, { messages })).messages;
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

// Collections (users only, the local account too; the API answers 401 otherwise).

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
