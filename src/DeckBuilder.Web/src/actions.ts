import * as api from './api';
import { openLoginPopup } from './auth';
import * as storage from './storage';
import { getState, setState, type Lang, type Toast } from './store';
import { applyTheme, readTheme, type Theme } from './theme';
import type { AnalyzeResponse, DeckDto } from './types';

const eagerDecks = 12;

interface AnalysisCache {
  text: string;
  provider: string | null;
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

/** Startup: API status, saved settings, the previously imported collection (from the cached analysis when still valid). */
export async function start(): Promise<void> {
  applyTheme(readTheme());
  setState({ startupError: null, theme: readTheme() });
  window.addEventListener('online', () => setState({ offline: false }));
  window.addEventListener('offline', () => setState({ offline: true }));

  const [lang, format] = await Promise.all([storage.getString(storage.keys.language), storage.getString(storage.keys.format)]);
  setState({ lang: lang === 'pl' ? 'pl' : 'en', format: format || null });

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
  if (status.providers.length > 0) void refreshUser();

  const text = await storage.getString(storage.keys.text);
  if (text) {
    const provider = await storage.getString(storage.keys.provider);
    await runAnalysis(text, provider === 'auto' ? null : provider, { persist: false, useCache: true });
  }
}

async function runAnalysis(text: string, provider: string | null, options: { persist: boolean; useCache: boolean }): Promise<void> {
  const { lang, format, status } = getState();
  setState({ analyzing: true, importError: null, importErrorDetail: null });
  try {
    let response: AnalyzeResponse | null = null;
    if (options.useCache) {
      const cached = await storage.getJson<AnalysisCache>(storage.keys.analysis);
      if (
        cached &&
        cached.text === text &&
        cached.provider === provider &&
        cached.format === format &&
        cached.lang === lang &&
        cached.response.indexVersion === status?.indexVersion
      ) {
        response = cached.response;
      }
    }
    if (!response) {
      response = await api.analyze({ text, provider, format, lang, eager: eagerDecks });
      const cache: AnalysisCache = { text, provider, format, lang, response };
      await storage.setJson(storage.keys.analysis, cache);
    }
    if (response.error) {
      setState({ importError: response.error, analysis: null, decks: {} });
      return;
    }
    setState({ analysis: response, text, provider, decks: {} });
    if (options.persist) {
      await storage.setString(storage.keys.text, text);
      await storage.setString(storage.keys.provider, provider ?? 'auto');
      await storage.persistIfPossible();
    }
  } catch (e) {
    setState({ importError: 'api', importErrorDetail: e instanceof Error ? e.message : String(e), analysis: null, decks: {} });
  } finally {
    setState({ analyzing: false });
  }
}

/** Imports an export, a pasted list or Arena JSON; the result lands in state.analysis (or state.importError). */
export function importText(text: string, provider: string | null = null): Promise<void> {
  return runAnalysis(text, provider, { persist: true, useCache: false });
}

/** Streams Player.log files to the API and imports the compact JSON it extracts. */
export async function importArenaFiles(files: File[]): Promise<void> {
  if (files.length === 0) return;
  setState({ analyzing: true, importError: null, importErrorDetail: null });
  try {
    const parsed = await api.parseArenaLogs(files);
    if (parsed.cards === 0) {
      setState({ importError: 'arena-empty', analysis: null, decks: {} });
      return;
    }
    await runAnalysis(parsed.text, 'arena', { persist: true, useCache: false });
  } catch (e) {
    setState({ importError: 'arena-read', importErrorDetail: e instanceof Error ? e.message : String(e) });
  } finally {
    setState({ analyzing: false });
  }
}

export async function clearCollection(): Promise<void> {
  setState({ text: null, provider: null, analysis: null, decks: {}, importError: null, importErrorDetail: null });
  await storage.remove(storage.keys.text);
  await storage.remove(storage.keys.provider);
  await storage.remove(storage.keys.analysis);
}

async function reanalyze(): Promise<void> {
  const { text, provider } = getState();
  if (text) await runAnalysis(text, provider, { persist: false, useCache: true });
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

/** A deck outside the eager set is built by the API on first open and kept for the session. */
export async function ensureDeck(unitId: string): Promise<DeckDto | null> {
  const s = getState();
  const known = s.analysis?.decks[unitId] ?? s.decks[unitId];
  if (known) return known;
  if (!s.text || !s.analysis || s.building === unitId) return null;
  const unit = s.analysis.ranked.find((r) => r.id === unitId);
  if (!unit || !unit.passesGate) return null;
  setState({ building: unitId });
  try {
    const deck = await api.buildDeck({ text: s.text, provider: s.provider, format: s.format, lang: s.lang, unitId });
    if (deck) setState({ decks: { ...getState().decks, [unitId]: deck } });
    return deck;
  } catch (e) {
    toast(e instanceof Error ? e.message : String(e), 'error');
    return null;
  } finally {
    setState({ building: null });
  }
}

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
}

export async function signOut(): Promise<void> {
  await api.logout();
  setState({ user: null });
}

export async function clearEverything(): Promise<void> {
  await clearCollection();
  await storage.clearAll();
  window.location.assign('/');
}
