import { useSyncExternalStore } from 'react';
import { noDeckFilter, type DeckFilter } from './decks';
import { readTheme, type Theme } from './theme';
import type { AnalyzeResponse, CollectionSummary, CustomDeckDto, DeckDto, SavedDeckDto, StatusDto, UserInfo } from './types';

export type Lang = 'en' | 'pl';

export interface Toast {
  text: string;
  kind: 'success' | 'warning' | 'error';
  /** A button in the toast, such as Undo. */
  action?: { label: string; run: () => void };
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
  /** Decks the signed-in user changed and kept, by unit id; null when anonymous or not loaded yet. */
  saved: Record<string, SavedDeckDto> | null;
  /** Saved decks as the server evaluated them against the current source, by unit id. */
  savedDecks: Record<string, DeckDto>;
  /** Decks the signed-in user builds card by card, by id; null when anonymous or not loaded yet. */
  custom: Record<string, CustomDeckDto> | null;
  /** Those decks completed with a mana base against the current source, by id. */
  customDecks: Record<string, DeckDto>;
  /** What the Decks page shows; kept for the session, so it is still set after opening a deck. */
  deckFilter: DeckFilter;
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
  saved: null,
  savedDecks: {},
  custom: null,
  customDecks: {},
  deckFilter: noDeckFilter,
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

/**
 * Ids the current scope resolves to, in the order of the collection list. "All" means every collection of owned cards:
 * wishlists hold cards the user does not have, so they count only when picked explicitly.
 */
export function scopeIds(s: AppState): string[] {
  if (!s.collections) return [];
  if (s.scope === 'all') return s.collections.filter((c) => c.kind !== 'wishlist').map((c) => c.id);
  const picked = s.scope;
  return s.collections.filter((c) => picked.includes(c.id)).map((c) => c.id);
}

/** Identifies the content of the collections in scope: an analysis built for another stamp is out of date. */
export function scopeStamp(s: AppState, ids: string[]): string {
  return (s.collections ?? [])
    .filter((c) => ids.includes(c.id))
    .map((c) => `${c.id}:${c.updatedAt}`)
    .join('|');
}
