import { useSyncExternalStore } from 'react';
import { readTheme, type Theme } from './theme';
import type { AiStatus, AnalyzeResponse, ChatMessageDto, CollectionSummary, CustomDeckDto, DeckDto, IdeasDto, StatusDto, UserInfo } from './types';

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

/**
 * The conversation about a deck (Ask) and the reply to its last message: being written ('running'), why it was not ('failed' with the
 * error, 'limit', …), or none expected ('idle'). Not loaded when it could not be read (the error says why): nothing is sent then.
 */
export interface Chat {
  messages: ChatMessageDto[];
  status: AiStatus | 'idle' | 'error';
  error: string | null;
  loaded: boolean;
}

/** A Claude question in progress that the Decks page shows: a build of a request, or the deck ideas. */
export interface Pending {
  jobId: string;
  /** What was asked, in the player's words (a build), or empty (the ideas). */
  label: string;
}

export interface AppState {
  status: StatusDto | null;
  ready: boolean;
  /** 'unreachable' | 'index' */
  startupError: string | null;
  lang: Lang;
  format: string | null;
  theme: Theme;
  /** Signed in, or the local account a server without sign-in gives its own machine (provider 'local'); null for a visitor. */
  user: UserInfo | null;
  authAvailable: boolean;
  offline: boolean;
  /** The signed-in user's collections; null when anonymous or not loaded yet. */
  collections: CollectionSummary[] | null;
  scope: Scope;
  source: Source | null;
  /** What the cards of the source matched; decks are built from the same source. */
  analysis: AnalyzeResponse | null;
  analyzing: boolean;
  importError: string | null;
  importErrorDetail: string | null;
  /** The decks the user keeps, by id: on the server when signed in, on this device otherwise; null until loaded. */
  custom: Record<string, CustomDeckDto> | null;
  /** Those decks as the server shows them against the current source, by id. */
  customDecks: Record<string, DeckDto>;
  /** The conversations about those decks loaded so far, by deck id: kept where the deck is. */
  chats: Record<string, Chat>;
  /** A deck Claude is building now. */
  designing: Pending | null;
  designError: string | null;
  /** The deck ideas of the current source, once asked for. */
  ideas: IdeasDto | null;
  ideasPending: Pending | null;
  ideasError: string | null;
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
  importError: null,
  importErrorDetail: null,
  custom: null,
  customDecks: {},
  chats: {},
  designing: null,
  designError: null,
  ideas: null,
  ideasPending: null,
  ideasError: null,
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
