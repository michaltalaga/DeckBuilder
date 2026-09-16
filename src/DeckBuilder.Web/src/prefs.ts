import { useState } from 'react';

// Small view preferences (list or grid, sort order) kept per device in localStorage, like the theme.

const prefix = 'deckbuilder.pref.';

export function readPref<T extends string>(name: string, allowed: readonly T[], fallback: T): T {
  try {
    const stored = localStorage.getItem(prefix + name);
    return stored !== null && (allowed as readonly string[]).includes(stored) ? (stored as T) : fallback;
  } catch {
    return fallback;
  }
}

export function writePref(name: string, value: string): void {
  try {
    localStorage.setItem(prefix + name, value);
  } catch {
    // storage unavailable: the choice lasts for the session
  }
}

export function clearPrefs(): void {
  try {
    for (const key of Object.keys(localStorage)) if (key.startsWith(prefix)) localStorage.removeItem(key);
  } catch {
    // ignore
  }
}

/** State that starts from, and is saved to, a stored preference. */
export function usePref<T extends string>(name: string, allowed: readonly T[], fallback: T): [T, (value: T) => void] {
  const [value, setValue] = useState<T>(() => readPref(name, allowed, fallback));
  return [
    value,
    (next: T) => {
      setValue(next);
      writePref(name, next);
    },
  ];
}
