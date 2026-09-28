import * as api from './api';
import { openLoginPopup } from './auth';
import type { DeckFilter } from './decks';
import * as storage from './storage';
import { getState, scopeIds, scopeStamp, setState, type Lang, type Scope, type Source, type Toast } from './store';
import { applyTheme, readTheme, type Theme } from './theme';
import { deckSource } from './deckTools';
import type { AnalyzeRequest, AnalyzeResponse, CardChangeResult, CollectionSummary, CustomDeckDto, DeckCardDto, DeckDto, ImportDeckResponse, ImportMode, ImportResult, MoveCardResult, SavedDeckDto } from './types';

const eagerDecks = 12;

/** Raised when the analysis response changes shape (2: the MTG Arena export), so an older saved analysis is fetched again. */
const analysisCacheVersion = 2;

interface AnalysisCache {
  version: number;
  source: Source;
  format: string | null;
  lang: Lang;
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

/** Startup: API status, saved settings, the user's collections, and the last analysis when it is still valid. */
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

  const status = await api.getStatus();
  if (!status) {
    setState({ startupError: 'unreachable' });
    return;
  }
  setState({ status, authAvailable: status.providers.length > 0, ready: status.indexReady });
  if (!status.indexReady) {
    setState({ startupError: status.indexError ?? 'index' });
    return;
  }

  if (status.providers.length > 0) await refreshUser();
  if (getState().user) {
    await Promise.all([loadCollections(), loadSavedDecks(), loadCustomDecks()]);
    if (scopeIds(getState()).length > 0) {
      await analyzeScope();
      return;
    }
  }

  const text = await storage.getString(storage.keys.text);
  if (text) {
    const provider = await storage.getString(storage.keys.provider);
    await runAnalysis({ kind: 'text', text, provider: provider === 'auto' ? null : provider }, { persist: false, useCache: true });
  }
}

function sourceFields(source: Source): Pick<AnalyzeRequest, 'text' | 'provider' | 'collectionIds'> {
  return source.kind === 'text' ? { text: source.text, provider: source.provider } : { collectionIds: source.ids };
}

async function runAnalysis(source: Source, options: { persist: boolean; useCache: boolean }): Promise<void> {
  const { lang, format, status } = getState();
  setState({ analyzing: true, importError: null, importErrorDetail: null });
  try {
    let response: AnalyzeResponse | null = null;
    if (options.useCache) {
      const cached = await storage.getJson<AnalysisCache>(storage.keys.analysis);
      if (
        cached &&
        cached.version === analysisCacheVersion &&
        JSON.stringify(cached.source) === JSON.stringify(source) &&
        cached.format === format &&
        cached.lang === lang &&
        cached.response.indexVersion === status?.indexVersion
      ) {
        response = cached.response;
      }
    }
    if (!response) {
      response = await api.analyze({ ...sourceFields(source), format, lang, eager: eagerDecks });
      const cache: AnalysisCache = { version: analysisCacheVersion, source, format, lang, response };
      await storage.setJson(storage.keys.analysis, cache);
    }
    if (response.error) {
      // Empty stored collections are a normal state, not an import error.
      setState({ importError: source.kind === 'text' ? response.error : null, analysis: null, source, decks: {} });
      return;
    }
    setState({ analysis: response, source, decks: {}, savedDecks: {}, customDecks: {} });
    if (options.persist && source.kind === 'text') {
      await storage.setString(storage.keys.text, source.text);
      await storage.setString(storage.keys.provider, source.provider ?? 'auto');
      await storage.persistIfPossible();
    }
  } catch (e) {
    setState({ importError: 'api', importErrorDetail: e instanceof Error ? e.message : String(e), analysis: null, decks: {} });
  } finally {
    setState({ analyzing: false });
  }
}

/** Quick mode: analyse pasted text or an export without saving it to a collection. */
export function importText(text: string, provider: string | null = null): Promise<void> {
  return runAnalysis({ kind: 'text', text, provider }, { persist: true, useCache: false });
}

/** Quick mode for MTG Arena: the API reads the running game's collection, which is then analysed like pasted text. */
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
  setState({ source: null, analysis: null, decks: {}, importError: null, importErrorDetail: null });
  if (scopeIds(getState()).length > 0) await analyzeScope();
}

/** Analyses the collections in scope; the cache is keyed by their ids and update stamps. */
export async function analyzeScope(): Promise<void> {
  const s = getState();
  const ids = scopeIds(s);
  if (ids.length === 0 || !s.collections) {
    if (s.source?.kind === 'collections') setState({ source: null, analysis: null, decks: {} });
    return;
  }
  await runAnalysis({ kind: 'collections', ids, stamp: scopeStamp(s, ids) }, { persist: false, useCache: true });
}

/**
 * Editing a collection does not re-run the deck engine; the decks pages call this instead, so the analysis runs once,
 * when decks are looked at, and only when a collection in scope changed since.
 */
export async function refreshAnalysisIfStale(): Promise<void> {
  const s = getState();
  if (!s.user || !s.collections || s.analyzing || s.source?.kind === 'text') return;
  const ids = scopeIds(s);
  const current = s.source?.kind === 'collections' ? s.source.stamp : null;
  if (ids.length === 0 ? current === null : current === scopeStamp(s, ids)) return;
  await analyzeScope();
}

async function reanalyze(): Promise<void> {
  const { source } = getState();
  if (!source) return;
  if (source.kind === 'collections') await analyzeScope();
  else await runAnalysis(source, { persist: false, useCache: true });
}

export async function setLang(lang: Lang): Promise<void> {
  setState({ lang });
  await storage.setString(storage.keys.language, lang);
  await reanalyze();
}

export async function setFormat(format: string | null): Promise<void> {
  setState({ format });
  if (format) await storage.setString(storage.keys.format, format);
  else await storage.remove(storage.keys.format);
  await reanalyze();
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

/** Narrows the Decks page; the analysis itself stays as it is. */
export function setDeckFilter(deckFilter: DeckFilter): void {
  setState({ deckFilter });
}

/** A deck outside the eager set is built by the API on first open and kept for the session. */
export async function ensureDeck(unitId: string): Promise<DeckDto | null> {
  const s = getState();
  const known = s.analysis?.decks[unitId] ?? s.decks[unitId];
  if (known) return known;
  if (!s.source || !s.analysis || s.building === unitId) return null;
  const unit = s.analysis.ranked.find((r) => r.id === unitId);
  if (!unit || !unit.passesGate) return null;
  setState({ building: unitId });
  try {
    const deck = await api.buildDeck({ ...sourceFields(s.source), format: s.format, lang: s.lang, unitId });
    if (deck) setState({ decks: { ...getState().decks, [unitId]: deck } });
    return deck;
  } catch (e) {
    toast(e instanceof Error ? e.message : String(e), 'error');
    return null;
  } finally {
    setState({ building: null });
  }
}

// Saved decks: decks the user changed (improved) and kept, one per unit.

export async function loadSavedDecks(): Promise<void> {
  if (!getState().user) {
    setState({ saved: null, savedDecks: {} });
    return;
  }
  try {
    const list = await api.listSavedDecks(getState().lang);
    setState({ saved: Object.fromEntries(list.map((d) => [d.unitId, d])), savedDecks: {} });
  } catch {
    if (getState().saved === null) setState({ saved: {} });
  }
}

/** The saved deck as the server evaluates it against the cards in scope (owned copies, cards to craft). */
export async function ensureSavedDeck(unitId: string): Promise<DeckDto | null> {
  const s = getState();
  const saved = s.saved?.[unitId];
  if (!saved) return null;
  const known = s.savedDecks[unitId];
  if (known) return known;
  try {
    const deck = await api.evaluateDeck({ ...deckSource(s.source), format: s.format, lang: s.lang, unitId, cards: saved.cards });
    setState({ savedDecks: { ...getState().savedDecks, [unitId]: deck } });
    return deck;
  } catch (e) {
    toast(e instanceof Error ? e.message : String(e), 'error');
    return null;
  }
}

/** Keeps a changed list as the deck of the unit; returns the saved deck it replaced, for Undo. */
export async function saveChangedDeck(unitId: string, cards: DeckCardDto[]): Promise<SavedDeckDto | null> {
  const s = getState();
  const previous = s.saved?.[unitId] ?? null;
  const saved = await api.saveDeck(unitId, s.format, cards, s.lang);
  const savedDecks = { ...getState().savedDecks };
  delete savedDecks[unitId];
  setState({ saved: { ...(getState().saved ?? {}), [unitId]: saved }, savedDecks });
  return previous;
}

/** Goes back to the deck the engine builds from the collection. */
export async function forgetChangedDeck(unitId: string): Promise<void> {
  await api.deleteSavedDeck(unitId);
  const saved = { ...(getState().saved ?? {}) };
  delete saved[unitId];
  const savedDecks = { ...getState().savedDecks };
  delete savedDecks[unitId];
  setState({ saved, savedDecks });
}

/** Undo of a save: the earlier saved list back, or the generated deck when there was none. */
export async function restoreChangedDeck(unitId: string, previous: SavedDeckDto | null): Promise<void> {
  if (previous) await saveChangedDeck(unitId, previous.cards);
  else await forgetChangedDeck(unitId);
}

// Decks built card by card.

export async function loadCustomDecks(): Promise<void> {
  if (!getState().user) {
    setState({ custom: null, customDecks: {} });
    return;
  }
  try {
    const list = await api.listCustomDecks();
    setState({ custom: Object.fromEntries(list.map((d) => [d.id, d])), customDecks: {} });
  } catch {
    if (getState().custom === null) setState({ custom: {} });
  }
}

/** A new, empty deck; returns its id. */
export async function createCustomDeck(name: string): Promise<string> {
  const deck = await api.createCustomDeck({ name, colors: '', cards: [], pinned: [] });
  setState({ custom: { ...(getState().custom ?? {}), [deck.id]: deck } });
  return deck.id;
}

/** Keeps a pasted deck list as a deck of one's own; returns it with what the list held that the deck does not. */
export async function importCustomDeck(text: string, name: string, into: string | null = null): Promise<ImportDeckResponse> {
  const result = await api.importCustomDeck(text, name, into);
  // The cards changed, so the completed deck is fetched again when shown.
  const customDecks = { ...getState().customDecks };
  delete customDecks[result.deck.id];
  setState({ custom: { ...(getState().custom ?? {}), [result.deck.id]: result.deck }, customDecks });
  return result;
}

/** Changes a built deck (name, colors, cards, pins); the completed deck is fetched again when shown. */
export async function saveCustomDeck(id: string, patch: Partial<Pick<CustomDeckDto, 'name' | 'colors' | 'format' | 'cards' | 'pinned'>>): Promise<CustomDeckDto | null> {
  const current = getState().custom?.[id];
  if (!current) return null;
  const next = { ...current, ...patch };
  const saved = await api.updateCustomDeck(id, { name: next.name, colors: next.colors, format: next.format ?? null, cards: next.cards, pinned: next.pinned });
  const customDecks = { ...getState().customDecks };
  delete customDecks[id];
  setState({ custom: { ...(getState().custom ?? {}), [id]: saved }, customDecks });
  return saved;
}

/** Adds the mana base the engine would pick to a deck built by hand, as the player's own cards to edit. */
export async function addLandsToCustomDeck(id: string): Promise<number> {
  const s = getState();
  const custom = s.custom?.[id];
  if (!custom) return 0;
  const filled = await api.completeDeck({ ...deckSource(s.source), format: custom.format ?? s.format, lang: s.lang, colors: custom.colors, cards: custom.cards, lands: true });
  const lands = [...filled.lands.map((e) => ({ name: e.name, copies: e.copies })), ...filled.basics.map((b) => ({ name: b.name, copies: b.count }))];
  if (lands.length === 0) return 0;
  const cards = [...custom.cards.filter((c) => !lands.some((l) => l.name === c.name)), ...lands];
  await saveCustomDeck(id, { cards });
  return lands.reduce((n, l) => n + l.copies, 0) - custom.cards.filter((c) => lands.some((l) => l.name === c.name)).reduce((n, c) => n + c.copies, 0);
}

export async function deleteCustomDeck(id: string): Promise<void> {
  await api.deleteCustomDeck(id);
  const custom = { ...(getState().custom ?? {}) };
  delete custom[id];
  setState({ custom });
}

/** The built deck completed with a mana base (owned lands, basics) against the cards in scope. */
export async function ensureCustomDeck(id: string): Promise<DeckDto | null> {
  const s = getState();
  const custom = s.custom?.[id];
  if (!custom) return null;
  const known = s.customDecks[id];
  if (known) return known;
  try {
    // No mana base of its own: a deck built by hand holds the cards the player picked, lands included.
    const deck = await api.completeDeck({ ...deckSource(s.source), format: custom.format ?? s.format, lang: s.lang, colors: custom.colors, cards: custom.cards, lands: false });
    // A newer version of the deck may have been saved meanwhile: keep this one only if it is still current.
    if (getState().custom?.[id]?.updatedAt === custom.updatedAt) setState({ customDecks: { ...getState().customDecks, [id]: deck } });
    return deck;
  } catch (e) {
    toast(e instanceof Error ? e.message : String(e), 'error');
    return null;
  }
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
    await Promise.all([loadCollections(), loadSavedDecks(), loadCustomDecks()]);
    if (scopeIds(getState()).length > 0) await analyzeScope();
  }
}

export async function signOut(): Promise<void> {
  await api.logout();
  const { source } = getState();
  setState({ user: null, collections: null, saved: null, savedDecks: {}, custom: null, customDecks: {} });
  if (source?.kind === 'collections') setState({ source: null, analysis: null, decks: {} });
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
