import * as api from './api';
import { openLoginPopup } from './auth';
import { colorCode, withLands } from './decks';
import * as storage from './storage';
import { getState, scopeIds, scopeStamp, setState, type Lang, type Scope, type Source, type Toast } from './store';
import { applyTheme, readTheme, type Theme } from './theme';
import { deckSource, waitForJob } from './deckTools';
import type {
  AnalyzeRequest,
  AnalyzeResponse,
  CardChangeResult,
  ChatMessageDto,
  CollectionSummary,
  CustomDeckDto,
  DeckDto,
  DesignDto,
  ImportMode,
  ImportResult,
  MoveCardResult,
  ParsedDeckDto,
  StatusDto,
  WildcardsDto,
} from './types';

/** Raised when the analysis response changes shape (3: the match report only), so an older saved analysis is fetched again. */
const analysisCacheVersion = 3;

interface AnalysisCache {
  version: number;
  source: Source;
  response: AnalyzeResponse;
}

let toastTimer: ReturnType<typeof setTimeout> | null = null;

/** Shows a message at the bottom; one with an action (Undo) stays a little longer. */
export function toast(text: string, kind: Toast['kind'] = 'success', action?: Toast['action']): void {
  setState({ toast: { text, kind, action } });
  if (toastTimer) clearTimeout(toastTimer);
  toastTimer = setTimeout(() => setState({ toast: null }), action ? 6000 : 3500);
}

export function dismissToast(): void {
  if (toastTimer) clearTimeout(toastTimer);
  setState({ toast: null });
}

/** Startup: API status, saved settings, the user's collections and decks, and the last analysis when it is still valid. */
export async function start(): Promise<void> {
  applyTheme(readTheme());
  setState({ startupError: null, theme: readTheme() });
  window.addEventListener('online', () => setState({ offline: false }));
  window.addEventListener('offline', () => setState({ offline: true }));

  const [lang, format, scope] = await Promise.all([
    storage.getString(storage.keys.language),
    storage.getString(storage.keys.format),
    storage.getJson<Scope>(storage.keys.scope),
  ]);
  setState({ lang: lang === 'pl' ? 'pl' : 'en', format: format || null, scope: scope ?? 'all' });

  if (!(await waitForIndex())) return;

  // Signed in, or the local account a server without sign-in gives its own machine. The pages show collections or the quick import
  // by it, so it is known before they render.
  await refreshUser();
  setState({ ready: true });
  if (getState().user) {
    await moveDeviceDecks();
    await loadCustomDecks();
    await loadCollections();
    if (scopeIds(getState()).length > 0) await analyzeScope();
    return;
  }

  await loadCustomDecks();
  const text = await storage.getString(storage.keys.text);
  if (text) {
    const provider = await storage.getString(storage.keys.provider);
    await runAnalysis({ kind: 'text', text, provider: provider === 'auto' ? null : provider }, { persist: false, useCache: true });
  }
}

/**
 * The API's status once its card index is loaded. On a first start the server builds the index from Scryfall's card data; the
 * setup screen shows that from the status polled here. Null when the server is unreachable, the build failed or there is no index.
 */
async function waitForIndex(): Promise<StatusDto | null> {
  for (;;) {
    const status = await api.getStatus();
    if (!status) {
      setState({ startupError: 'unreachable' });
      return null;
    }
    setState({ status, authAvailable: status.providers.length > 0 });
    if (status.indexReady) return status;
    if (!status.build || status.build.error) {
      setState({ startupError: status.build?.error ?? status.indexError ?? 'index' });
      return null;
    }
    await new Promise((resolve) => setTimeout(resolve, 1000));
  }
}

/** The startup screen's Try again: after a failed build of the card index it starts the build again, then starts over. */
export async function retryStart(): Promise<void> {
  if (getState().status?.build?.error) {
    try {
      await api.buildIndex();
    } catch {
      // start() reads the status, which says what is wrong
    }
  }
  await start();
}

function sourceFields(source: Source): Pick<AnalyzeRequest, 'text' | 'provider' | 'collectionIds'> {
  return source.kind === 'text' ? { text: source.text, provider: source.provider } : { collectionIds: source.ids };
}

async function runAnalysis(source: Source, options: { persist: boolean; useCache: boolean }): Promise<void> {
  const { lang, status } = getState();
  setState({ analyzing: true, importError: null, importErrorDetail: null });
  try {
    let response: AnalyzeResponse | null = null;
    if (options.useCache) {
      const cached = await storage.getJson<AnalysisCache>(storage.keys.analysis);
      if (cached && cached.version === analysisCacheVersion && JSON.stringify(cached.source) === JSON.stringify(source) && cached.response.indexVersion === status?.indexVersion) {
        response = cached.response;
      }
    }
    if (!response) {
      response = await api.analyze({ ...sourceFields(source), lang });
      const cache: AnalysisCache = { version: analysisCacheVersion, source, response };
      await storage.setJson(storage.keys.analysis, cache);
    }
    const sourceChanged = JSON.stringify(getState().source) !== JSON.stringify(source);
    if (response.error) {
      // Empty stored collections are a normal state, not an import error.
      setState({ importError: source.kind === 'text' ? response.error : null, analysis: null, source });
      return;
    }
    // Owned copies come from the source: decks are shown again against the new one, and its ideas are its own.
    setState({ analysis: response, source, customDecks: {}, ...(sourceChanged ? { ideas: null, ideasError: null } : {}) });
    if (options.persist && source.kind === 'text') {
      await storage.setString(storage.keys.text, source.text);
      await storage.setString(storage.keys.provider, source.provider ?? 'auto');
      await storage.persistIfPossible();
    }
  } catch (e) {
    setState({ importError: 'api', importErrorDetail: e instanceof Error ? e.message : String(e), analysis: null });
  } finally {
    setState({ analyzing: false });
  }
}

/** Quick mode: look up pasted text or an export without saving it to a collection. */
export function importText(text: string, provider: string | null = null): Promise<void> {
  return runAnalysis({ kind: 'text', text, provider }, { persist: true, useCache: false });
}

/** Quick mode for MTG Arena: the API reads the running game's collection, which is then looked up like pasted text. */
export async function importFromArena(): Promise<void> {
  setState({ analyzing: true, importError: null, importErrorDetail: null });
  try {
    const arena = await api.readArenaCollection();
    await runAnalysis({ kind: 'text', text: arena.text, provider: 'arena' }, { persist: true, useCache: false });
  } catch (e) {
    const code = arenaErrorCode(e);
    setState({ importError: code, importErrorDetail: code === 'api' && e instanceof Error ? e.message : null });
  } finally {
    setState({ analyzing: false });
  }
}

/** The code the API gave for an Arena read that failed ('arena-not-running', …), or 'api' when the call itself failed. */
function arenaErrorCode(e: unknown): string {
  return e instanceof api.ApiError && e.status === 422 && e.message.startsWith('arena-') ? e.message : 'api';
}

/** Forgets the quick import; a signed-in user falls back to the collections in scope. */
export async function clearCollection(): Promise<void> {
  await storage.remove(storage.keys.text);
  await storage.remove(storage.keys.provider);
  await storage.remove(storage.keys.analysis);
  setState({ source: null, analysis: null, customDecks: {}, ideas: null, importError: null, importErrorDetail: null });
  if (scopeIds(getState()).length > 0) await analyzeScope();
}

/** Looks up the collections in scope; the cache is keyed by their ids and update stamps. */
export async function analyzeScope(): Promise<void> {
  const s = getState();
  const ids = scopeIds(s);
  if (ids.length === 0 || !s.collections) {
    if (s.source?.kind === 'collections') setState({ source: null, analysis: null, customDecks: {}, ideas: null });
    return;
  }
  await runAnalysis({ kind: 'collections', ids, stamp: scopeStamp(s, ids) }, { persist: false, useCache: true });
}

/**
 * Editing a collection does not look the cards up again; the decks pages call this instead, so it runs once, when decks are looked
 * at, and only when a collection in scope changed since.
 */
export async function refreshAnalysisIfStale(): Promise<void> {
  const s = getState();
  if (!s.user || !s.collections || s.analyzing || s.source?.kind === 'text') return;
  const ids = scopeIds(s);
  const current = s.source?.kind === 'collections' ? s.source.stamp : null;
  if (ids.length === 0 ? current === null : current === scopeStamp(s, ids)) return;
  await analyzeScope();
}

export async function setLang(lang: Lang): Promise<void> {
  // Deck checks come worded in the language: they are fetched again when shown.
  setState({ lang, customDecks: {} });
  await storage.setString(storage.keys.language, lang);
}

/** The format new decks are built for unless one is picked for them. */
export async function setFormat(format: string | null): Promise<void> {
  setState({ format });
  if (format) await storage.setString(storage.keys.format, format);
  else await storage.remove(storage.keys.format);
}

export function setTheme(theme: Theme): void {
  applyTheme(theme);
  setState({ theme });
}

export async function setScope(scope: Scope): Promise<void> {
  setState({ scope });
  await storage.setJson(storage.keys.scope, scope);
  await analyzeScope();
}

// Claude builds decks: from a request, or from one of the deck ideas of the collection.

/** What the Decks page asks Claude to build. */
export interface BuildAsk {
  request: string;
  format: string | null;
  /** WUBRG letters; empty lets Claude choose. */
  colors: string;
  budget: WildcardsDto;
  /** What the page calls the deck while Claude builds it; the request when none. */
  label?: string;
}

/**
 * Asks Claude for a deck from the cards of the source and keeps it as a deck of the user's, returning its id; null when it could not
 * be built (the reason is in designError) or when another build replaced this one meanwhile. The build runs as a job the page polls;
 * the player may leave the page, and the deck is kept when it is done.
 */
export async function buildWithClaude(ask: BuildAsk, refresh = false): Promise<string | null> {
  const s = getState();
  if (!s.source) return null;
  setState({ designError: null });
  try {
    const response = await api.buildDeck({ ...sourceFields(s.source), request: ask.request, format: ask.format, colors: ask.colors, budget: ask.budget, lang: s.lang, refresh });
    if (response.status === 'ready' && response.design) return await keepDesign(response.design);
    if (response.status !== 'running' || !response.jobId) {
      setState({ designError: response.status });
      return null;
    }
    const jobId = response.jobId;
    setState({ designing: { jobId, label: ask.label ?? ask.request } });
    const job = await waitForJob(jobId, () => getState().designing?.jobId !== jobId);
    if (getState().designing?.jobId !== jobId) return null;
    setState({ designing: null });
    if (job?.status === 'done' && job.design) return await keepDesign(job.design);
    setState({ designError: job?.error ?? 'failed' });
    return null;
  } catch (e) {
    setState({ designing: null, designError: e instanceof Error ? e.message : String(e) });
    return null;
  }
}

/** Forgets the build being waited for (its deck is not kept). */
export function cancelBuild(): void {
  setState({ designing: null });
}

/** The deck Claude built, kept with its plan; its colors are the ones it plays. */
async function keepDesign(design: DesignDto): Promise<string> {
  return createCustomDeck({
    name: design.name.trim() || design.plan.name || 'Deck',
    colors: colorCode(design.colors),
    format: design.format ?? null,
    cards: design.cards,
    pinned: [],
    plan: design.plan,
  });
}

/** The format and colors the deck ideas were last asked for. */
let ideasAsked: { format: string | null; colors: string } = { format: null, colors: '' };

/** What can I build? Deck ideas from the cards of the source; kept for the session. */
export async function askIdeas(format: string | null, colors: string, refresh = false): Promise<void> {
  const s = getState();
  if (!s.source) return;
  ideasAsked = { format, colors };
  setState({ ideasError: null });
  try {
    const response = await api.deckIdeas({ ...sourceFields(s.source), format, colors, lang: s.lang, refresh });
    if (response.status === 'ready' && response.ideas) {
      setState({ ideas: response.ideas });
      return;
    }
    if (response.status !== 'running' || !response.jobId) {
      setState({ ideasError: response.status });
      return;
    }
    const jobId = response.jobId;
    setState({ ideasPending: { jobId, label: '' } });
    const job = await waitForJob(jobId, () => getState().ideasPending?.jobId !== jobId);
    if (getState().ideasPending?.jobId !== jobId) return;
    if (job?.status === 'done' && job.ideas) setState({ ideas: job.ideas, ideasPending: null });
    else setState({ ideasPending: null, ideasError: job?.error ?? 'failed' });
  } catch (e) {
    setState({ ideasPending: null, ideasError: e instanceof Error ? e.message : String(e) });
  }
}

/** Other deck ideas for the same format and colors. */
export function moreIdeas(): Promise<void> {
  return askIdeas(ideasAsked.format, ideasAsked.colors, true);
}

// The decks the user keeps: on the server for a user (the local account too), on this device otherwise.

/** The decks of the device, kept for a user who is not signed in. */
async function deviceDecks(): Promise<CustomDeckDto[]> {
  return (await storage.getJson<CustomDeckDto[]>(storage.keys.decks)) ?? [];
}

async function storeDeviceDecks(custom: Record<string, CustomDeckDto>): Promise<void> {
  await storage.setJson(storage.keys.decks, Object.values(custom));
}

/** An id for a deck kept on the device. */
function newId(): string {
  try {
    return crypto.randomUUID();
  } catch {
    return `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
  }
}

export async function loadCustomDecks(): Promise<void> {
  // Conversations are kept where the decks are: they load again from there.
  if (!getState().user) {
    const list = await deviceDecks();
    setState({ custom: Object.fromEntries(list.map((d) => [d.id, d])), customDecks: {}, chats: {} });
    return;
  }
  try {
    const list = await api.listCustomDecks();
    setState({ custom: Object.fromEntries(list.map((d) => [d.id, d])), customDecks: {}, chats: {} });
  } catch {
    if (getState().custom === null) setState({ custom: {} });
  }
}

export type DeckFields = Pick<CustomDeckDto, 'name' | 'colors' | 'format' | 'cards' | 'pinned' | 'plan'>;

/** A new deck (empty unless fields are given); returns its id. */
export async function createCustomDeck(fields: Partial<DeckFields> & { name: string }): Promise<string> {
  const request = { name: fields.name, colors: fields.colors ?? '', format: fields.format ?? null, cards: fields.cards ?? [], pinned: fields.pinned ?? [], plan: fields.plan ?? null };
  const deck: CustomDeckDto = getState().user ? await api.createCustomDeck(request) : { id: newId(), ...request, updatedAt: new Date().toISOString() };
  const custom = { ...(getState().custom ?? {}), [deck.id]: deck };
  setState({ custom });
  if (!getState().user) await storeDeviceDecks(custom);
  return deck.id;
}

/** What a pasted deck list became: the deck, and what the list held that the deck does not. */
export interface ImportedDeck {
  deck: CustomDeckDto;
  sideboard: ParsedDeckDto['sideboard'];
  unmatched: ParsedDeckDto['unmatched'];
}

/**
 * Keeps a pasted deck list as a deck of one's own, or, with <paramref name="into"/>, as the cards of that deck: its name, colors,
 * format and plan stay, and so do its pins that are still in the list. Nothing is pinned in a new deck.
 */
export async function importCustomDeck(text: string, name: string, into: string | null = null): Promise<ImportedDeck> {
  const parsed = await api.parseDeck(text);
  const target = into ? getState().custom?.[into] : null;
  let deck: CustomDeckDto | null;
  if (target) {
    deck = await saveCustomDeck(target.id, { cards: parsed.cards, pinned: target.pinned.filter((p) => parsed.cards.some((c) => c.name === p)) });
  } else {
    const id = await createCustomDeck({ name: (parsed.name ?? name).trim().slice(0, 100) || name, cards: parsed.cards });
    deck = getState().custom?.[id] ?? null;
  }
  if (!deck) throw new Error('The deck could not be kept.');
  return { deck, sideboard: parsed.sideboard, unmatched: parsed.unmatched };
}

/** Changes a deck (name, colors, format, cards, pins, plan); the deck is shown again from the server when next looked at. */
export async function saveCustomDeck(id: string, patch: Partial<DeckFields>): Promise<CustomDeckDto | null> {
  const current = getState().custom?.[id];
  if (!current) return null;
  const next = { ...current, ...patch };
  const saved: CustomDeckDto = getState().user
    ? await api.updateCustomDeck(id, { name: next.name, colors: next.colors, format: next.format ?? null, cards: next.cards, pinned: next.pinned, plan: next.plan ?? null })
    : { ...next, updatedAt: new Date().toISOString() };
  const customDecks = { ...getState().customDecks };
  delete customDecks[id];
  const custom = { ...(getState().custom ?? {}), [id]: saved };
  setState({ custom, customDecks });
  if (!getState().user) await storeDeviceDecks(custom);
  return saved;
}

/** Adds the mana base the app picks (owned lands of the deck's colors, then basics) to a deck, as the player's own cards to edit. */
export async function addLandsToCustomDeck(id: string): Promise<number> {
  const s = getState();
  const custom = s.custom?.[id];
  if (!custom) return 0;
  const filled = await api.completeDeck({ ...deckSource(s.source), format: custom.format ?? s.format, lang: s.lang, colors: custom.colors, cards: custom.cards, lands: true, plan: custom.plan ?? null });
  // The lands the deck has, basics too, stay as the player set them: the mana base only adds.
  const cards = withLands(custom.cards, filled.lands);
  const added = cards.reduce((n, c) => n + c.copies, 0) - custom.cards.reduce((n, c) => n + c.copies, 0);
  if (added <= 0) return 0;
  await saveCustomDeck(id, { cards });
  return added;
}

/** Deletes a deck and the conversation about it (the server deletes that with the deck). */
export async function deleteCustomDeck(id: string): Promise<void> {
  if (getState().user) await api.deleteCustomDeck(id);
  const custom = { ...(getState().custom ?? {}) };
  delete custom[id];
  const chats = { ...getState().chats };
  delete chats[id];
  setState({ custom, chats });
  if (!getState().user) {
    await storeDeviceDecks(custom);
    await storage.remove(storage.chatKey(id));
  }
}

/** The deck as the server shows it against the cards in scope: owned copies, curve, sources, checks. */
export async function ensureCustomDeck(id: string): Promise<DeckDto | null> {
  const s = getState();
  const custom = s.custom?.[id];
  if (!custom) return null;
  const known = s.customDecks[id];
  if (known) return known;
  try {
    // No mana base of its own: a deck holds the cards the player keeps, lands included.
    const deck = await api.completeDeck({ ...deckSource(s.source), format: custom.format ?? s.format, lang: s.lang, colors: custom.colors, cards: custom.cards, lands: false, plan: custom.plan ?? null });
    // The cards in scope changed meanwhile (on a reload the collection loads while this was asked): ask again, so the copies owned
    // are those of the cards now in scope.
    if (getState().source !== s.source) return await ensureCustomDeck(id);
    // A newer version of the deck may have been saved meanwhile: keep this one only if it is still current.
    if (getState().custom?.[id]?.updatedAt === custom.updatedAt) setState({ customDecks: { ...getState().customDecks, [id]: deck } });
    return deck;
  } catch (e) {
    toast(e instanceof Error ? e.message : String(e), 'error');
    return null;
  }
}

/**
 * Decks kept on this device move to the account (on sign-in, and on a start with a user, the local account too): they were the
 * user's all along. Two tabs starting at once take turns, so the second finds nothing left to move.
 */
async function moveDeviceDecks(): Promise<void> {
  if ('locks' in navigator) await navigator.locks.request('deckbuilder.decks.device', moveDeviceDecksNow);
  else await moveDeviceDecksNow();
}

/**
 * The one changed last moves last, so it stays first in the list; a deck that cannot move stays here for the next try. The conversation
 * about a deck moves with it.
 */
async function moveDeviceDecksNow(): Promise<void> {
  const list = await deviceDecks();
  if (list.length === 0) return;
  const left: CustomDeckDto[] = [];
  for (const d of [...list].sort((a, b) => a.updatedAt.localeCompare(b.updatedAt))) {
    let created: CustomDeckDto;
    try {
      created = await api.createCustomDeck({ name: d.name, colors: d.colors, format: d.format ?? null, cards: d.cards, pinned: d.pinned, plan: d.plan ?? null });
    } catch {
      left.push(d);
      continue;
    }
    const chat = await storage.getJson<ChatMessageDto[]>(storage.chatKey(d.id));
    if (chat?.length) {
      try {
        await api.saveDeckChat(created.id, chat);
      } catch {
        // The deck moved: its conversation is lost rather than kept here, where nothing would read it.
      }
    }
    await storage.remove(storage.chatKey(d.id));
  }
  if (left.length === 0) await storage.remove(storage.keys.decks);
  else await storage.setJson(storage.keys.decks, left);
}

// Account

export async function refreshUser(): Promise<void> {
  setState({ user: await api.getMe() });
}

/** Signs in through a popup; falls back to a full-page redirect when popups are blocked. */
export async function signIn(returnUrl: string): Promise<void> {
  const result = await openLoginPopup(api.loginUrl('google', '/auth/popup-done'));
  if (result === 'blocked') {
    window.location.assign(api.loginUrl('google', returnUrl));
    return;
  }
  await refreshUser();
  if (getState().user) {
    await moveDeviceDecks();
    await Promise.all([loadCollections(), loadCustomDecks()]);
    // The quick import is for visitors: a user builds from their collections.
    if (getState().source?.kind === 'text') setState({ source: null, analysis: null, customDecks: {}, ideas: null, ideasError: null });
    if (scopeIds(getState()).length > 0) await analyzeScope();
  }
}

export async function signOut(): Promise<void> {
  await api.logout();
  const { source } = getState();
  setState({ user: null, collections: null, custom: null, customDecks: {} });
  if (source?.kind === 'collections') setState({ source: null, analysis: null, ideas: null });
  await loadCustomDecks();
}

export async function clearEverything(): Promise<void> {
  await clearCollection();
  await storage.clearAll();
  window.location.assign('/');
}

// Collections

export async function loadCollections(): Promise<void> {
  if (!getState().user) {
    setState({ collections: null });
    return;
  }
  try {
    const collections = await api.listCollections();
    setState({ collections: collections.sort((a, b) => byName(a.name, b.name)) });
  } catch {
    if (getState().collections === null) setState({ collections: [] });
  }
}

/** Puts a collection's new name, kind or counts into the list, so the list and the analysis stamp stay current without a reload. */
function patchCollection(summary: CollectionSummary): void {
  const { collections } = getState();
  if (!collections) return;
  const rest = collections.filter((c) => c.id !== summary.id);
  const summaryOnly: CollectionSummary = {
    id: summary.id,
    name: summary.name,
    kind: summary.kind,
    cardCount: summary.cardCount,
    copyCount: summary.copyCount,
    updatedAt: summary.updatedAt,
  };
  setState({ collections: [...rest, summaryOnly].sort((a, b) => byName(a.name, b.name)) });
}

function byName(a: string, b: string): number {
  return a.localeCompare(b, undefined, { sensitivity: 'base' }) || (a < b ? -1 : a > b ? 1 : 0);
}

export async function createCollection(name: string, kind: string): Promise<CollectionSummary> {
  const created = await api.createCollection(name, kind);
  patchCollection(created);
  return created;
}

export async function saveCollection(id: string, name: string, kind: string): Promise<CollectionSummary> {
  const saved = await api.updateCollection(id, name, kind);
  patchCollection(saved);
  return saved;
}

export async function deleteCollection(id: string): Promise<void> {
  await api.deleteCollection(id);
  const { scope, collections } = getState();
  if (collections) setState({ collections: collections.filter((c) => c.id !== id) });
  if (scope !== 'all') {
    const next = scope.filter((x) => x !== id);
    setState({ scope: next.length > 0 ? next : 'all' });
    await storage.setJson(storage.keys.scope, next.length > 0 ? next : 'all');
  }
}

export async function importIntoCollection(id: string, text: string, provider: string | null, mode: ImportMode): Promise<ImportResult> {
  const result = await api.importIntoCollection(id, text, provider, mode);
  patchCollection(result.collection);
  return result;
}

/** Replaces the collection's cards with the collection of MTG Arena running on this machine. */
export async function syncCollectionFromArena(id: string): Promise<ImportResult> {
  const result = await api.syncCollectionFromArena(id);
  patchCollection(result.collection);
  return result;
}

export async function addCollectionCard(id: string, name: string, quantity: number): Promise<CardChangeResult> {
  const result = await api.addCard(id, name, quantity);
  patchCollection(result.collection);
  return result;
}

export async function setCollectionCardQuantity(id: string, cardId: number, quantity: number): Promise<CardChangeResult> {
  const result = await api.setCardQuantity(id, cardId, quantity);
  patchCollection(result.collection);
  return result;
}

export async function moveCollectionCard(id: string, cardId: number, targetId: string, quantity: number): Promise<MoveCardResult> {
  const result = await api.moveCard(id, cardId, targetId, quantity);
  patchCollection(result.from.collection);
  patchCollection(result.to.collection);
  return result;
}
