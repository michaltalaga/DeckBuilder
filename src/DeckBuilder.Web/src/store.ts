import { useSyncExternalStore } from 'react';
import { readTheme, type Theme } from './theme';
import type { AnalyzeResponse, CollectionSummary, DeckDto, StatusDto, UserInfo } from './types';

export type Lang = 'en' | 'pl';

export interface Toast {
  text: string;
  kind: 'success' | 'warning' | 'error';
}

/** What the current analysis was computed from: pasted text (quick mode) or stored collections of the signed-in user. */
export type Source =
  | { kind: 'text'; text: string; provider: string | null }
  | { kind: 'collections'; ids: string[]; stamp: string };

/** Which collections the decks are built from: every collection or a chosen subset. */
export type Scope = 'all' | string[];

export interface AppState {
  status: StatusDto | null;
  ready: boolean;
  /** 'unreachable' | 'index' */
  startupError: string | null;
  lang: Lang;
  format: string | null;
  theme: Theme;
  user: UserInfo | null;
  authAvailable: boolean;
  offline: boolean;
  /** The signed-in user's collections; null when anonymous or not loaded yet. */
  collections: CollectionSummary[] | null;
  scope: Scope;
  source: Source | null;
  analysis: AnalyzeResponse | null;
  analyzing: boolean;
  /** Unit id of a deck being built on demand. */
  building: string | null;
  importError: string | null;
  importErrorDetail: string | null;
  /** Decks built on demand, beyond the eager set of the analysis. */
  decks: Record<string, DeckDto>;
  toast: Toast | null;
}

const initial: AppState = {
  status: null,
  ready: false,
  startupError: null,
  lang: 'en',
  format: null,
  theme: readTheme(),
  user: null,
  authAvailable: false,
  offline: typeof navigator !== 'undefined' && navigator.onLine === false,
  collections: null,
  scope: 'all',
  source: null,
  analysis: null,
  analyzing: false,
  building: null,
  importError: null,
  importErrorDetail: null,
  decks: {},
  toast: null,
};

let state: AppState = initial;
const listeners = new Set<() => void>();

export function getState(): AppState {
  return state;
}

export function setState(patch: Partial<AppState>): void {
  state = { ...state, ...patch };
  for (const listener of listeners) listener();
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

/** The whole app state; the app is small enough that every subscriber re-rendering on any change is fine. */
export function useAppState(): AppState {
  return useSyncExternalStore(subscribe, getState, getState);
}

export function hasCollection(s: AppState): boolean {
  return s.analysis !== null && !s.analysis.error;
}

/** Ids the current scope resolves to, in the order of the collection list. */
export function scopeIds(s: AppState): string[] {
  if (!s.collections) return [];
  const all = s.collections.map((c) => c.id);
  return s.scope === 'all' ? all : all.filter((id) => s.scope.includes(id));
}
