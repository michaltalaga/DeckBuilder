import { useSyncExternalStore } from 'react';
import { readTheme, type Theme } from './theme';
import type { AnalyzeResponse, DeckDto, StatusDto, UserInfo } from './types';

export type Lang = 'en' | 'pl';

export interface Toast {
  text: string;
  kind: 'success' | 'warning' | 'error';
}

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
  /** The collection text as imported (an export, a pasted list or the compact Arena JSON). */
  text: string | null;
  provider: string | null;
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
  text: null,
  provider: null,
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
