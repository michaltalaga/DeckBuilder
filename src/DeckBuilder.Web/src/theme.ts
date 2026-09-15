export type Theme = 'system' | 'light' | 'dark';

const key = 'deckbuilder.theme';
const media = typeof window !== 'undefined' && 'matchMedia' in window ? window.matchMedia('(prefers-color-scheme: dark)') : null;
let current: Theme = 'system';

export function readTheme(): Theme {
  try {
    const stored = localStorage.getItem(key);
    return stored === 'dark' || stored === 'light' ? stored : 'system';
  } catch {
    return 'system';
  }
}

export function applyTheme(theme: Theme): void {
  current = theme;
  const dark = theme === 'dark' || (theme === 'system' && media?.matches === true);
  document.documentElement.dataset.theme = dark ? 'dark' : 'light';
  try {
    if (theme === 'system') localStorage.removeItem(key);
    else localStorage.setItem(key, theme);
  } catch {
    // ignore
  }
}

media?.addEventListener('change', () => {
  if (current === 'system') applyTheme('system');
});
