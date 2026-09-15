import * as api from './api';
import { openLoginPopup } from './auth';
import * as storage from './storage';
import { getState, scopeIds, setState, type Lang, type Scope, type Source, type Toast } from './store';
import { applyTheme, readTheme, type Theme } from './theme';
import type { AnalyzeRequest, AnalyzeResponse, CollectionCard, CollectionDetail, DeckDto, ImportMode, ImportResult } from './types';

const eagerDecks = 12;

interface AnalysisCache {
  source: Source;
  format: string | null;
  lang: Lang;
  response: AnalyzeResponse;
}

let toastTimer: ReturnType<typeof setTimeout> | null = null;

export function toast(text: string, kind: Toast['kind'] = 'success'): void {
  setState({ toast: { text, kind } });
  if (toastTimer) clearTimeout(toastTimer);
  toastTimer = setTimeout(() => setState({ toast: null }), 3500);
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
    await loadCollections();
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
      const cache: AnalysisCache = { source, format, lang, response };
      await storage.setJson(storage.keys.analysis, cache);
    }
    if (response.error) {
      // Empty stored collections are a normal state, not an import error.
      setState({ importError: source.kind === 'text' ? response.error : null, analysis: null, source, decks: {} });
      return;
    }
    setState({ analysis: response, source, decks: {} });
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

/** Quick mode for Arena logs: the API extracts the compact JSON, which is then analysed like pasted text. */
export async function importArenaFiles(files: File[]): Promise<void> {
  if (files.length === 0) return;
  setState({ analyzing: true, importError: null, importErrorDetail: null });
  try {
    const parsed = await api.parseArenaLogs(files);
    if (parsed.cards === 0) {
      setState({ importError: 'arena-empty', analysis: null, decks: {} });
      return;
    }
    await runAnalysis({ kind: 'text', text: parsed.text, provider: 'arena' }, { persist: true, useCache: false });
  } catch (e) {
    setState({ importError: 'arena-read', importErrorDetail: e instanceof Error ? e.message : String(e) });
  } finally {
    setState({ analyzing: false });
  }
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
  const stamp = s.collections
    .filter((c) => ids.includes(c.id))
    .map((c) => `${c.id}:${c.updatedAt}`)
    .join('|');
  await runAnalysis({ kind: 'collections', ids, stamp }, { persist: false, useCache: true });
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
    await loadCollections();
    if (scopeIds(getState()).length > 0) await analyzeScope();
  }
}

export async function signOut(): Promise<void> {
  await api.logout();
  const { source } = getState();
  setState({ user: null, collections: null });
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
    setState({ collections: await api.listCollections() });
  } catch {
    setState({ collections: [] });
  }
}

/** After any change: refresh the list (counts, stamps) and re-run the analysis when it is built from collections. */
async function afterCollectionsChanged(): Promise<void> {
  await loadCollections();
  const { source, user } = getState();
  if (user && (source === null || source.kind === 'collections')) await analyzeScope();
}

export async function createCollection(name: string, kind: string): Promise<CollectionDetail> {
  const created = await api.createCollection(name, kind);
  await afterCollectionsChanged();
  return created;
}

export async function saveCollection(id: string, name: string, kind: string): Promise<CollectionDetail> {
  const saved = await api.updateCollection(id, name, kind);
  await afterCollectionsChanged();
  return saved;
}

export async function deleteCollection(id: string): Promise<void> {
  await api.deleteCollection(id);
  const { scope } = getState();
  if (scope !== 'all') {
    const next = scope.filter((x) => x !== id);
    setState({ scope: next });
    await storage.setJson(storage.keys.scope, next);
  }
  await afterCollectionsChanged();
}

export async function importIntoCollection(id: string, text: string, provider: string | null, mode: ImportMode): Promise<ImportResult> {
  const result = await api.importIntoCollection(id, text, provider, mode);
  await afterCollectionsChanged();
  return result;
}

/** Null when the logs contained no cards. */
export async function importArenaIntoCollection(id: string, files: File[], mode: ImportMode): Promise<ImportResult | null> {
  const parsed = await api.parseArenaLogs(files);
  if (parsed.cards === 0) return null;
  return importIntoCollection(id, parsed.text, 'arena', mode);
}

export async function setCollectionCard(id: string, name: string, quantity: number): Promise<CollectionCard | null> {
  const card = await api.setCard(id, name, quantity);
  await afterCollectionsChanged();
  return card;
}

export async function removeCollectionCard(id: string, cardId: number): Promise<void> {
  await api.removeCard(id, cardId);
  await afterCollectionsChanged();
}
