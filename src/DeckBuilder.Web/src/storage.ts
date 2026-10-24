import { clear, del, get, set } from 'idb-keyval';
import { clearPrefs } from './prefs';

// IndexedDB key/value persistence with a no-op fallback (private mode, blocked storage).

export const keys = {
  text: 'collection.text',
  provider: 'collection.provider',
  language: 'settings.language',
  format: 'settings.format',
  analysis: 'analysis.cache',
  scope: 'decks.scope',
  /** The decks of a user who is not signed in. */
  decks: 'decks.device',
} as const;

/** The conversation about a deck kept on this device (Ask). */
export function chatKey(deckId: string): string {
  return `decks.chat.${deckId}`;
}

export async function getString(key: string): Promise<string | null> {
  try {
    const value = await get<string>(key);
    return typeof value === 'string' ? value : null;
  } catch {
    return null;
  }
}

export async function setString(key: string, value: string): Promise<void> {
  try {
    await set(key, value);
  } catch {
    // storage unavailable: the app still works for the session
  }
}

export async function getJson<T>(key: string): Promise<T | null> {
  const raw = await getString(key);
  if (raw === null) return null;
  try {
    return JSON.parse(raw) as T;
  } catch {
    return null;
  }
}

export function setJson(key: string, value: unknown): Promise<void> {
  return setString(key, JSON.stringify(value));
}

export async function remove(key: string): Promise<void> {
  try {
    await del(key);
  } catch {
    // ignore
  }
}

export async function clearAll(): Promise<void> {
  try {
    await clear();
  } catch {
    // ignore
  }
  try {
    localStorage.removeItem('deckbuilder.theme');
  } catch {
    // ignore
  }
  clearPrefs();
  try {
    const names = await caches.keys();
    await Promise.all(names.filter((n) => n.includes('card-images')).map((n) => caches.delete(n)));
  } catch {
    // no cache API
  }
}

export async function persistIfPossible(): Promise<void> {
  try {
    if (navigator.storage?.persist) await navigator.storage.persist();
  } catch {
    // not supported
  }
}
