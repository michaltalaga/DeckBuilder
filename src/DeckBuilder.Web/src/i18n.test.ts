import { describe, expect, it } from 'vitest';
import { dictionaries, formatAgo, t } from './i18n';

describe('i18n', () => {
  it('has the same keys in English and Polish', () => {
    const en = Object.keys(dictionaries.en).sort();
    const pl = Object.keys(dictionaries.pl).sort();
    expect(pl).toEqual(en);
  });

  it('formats placeholders and falls back to English', () => {
    expect(t('pl', 'collection.arena.partial', 3, 1)).toContain('talie: 3');
    expect(t('en', 'no.such.key')).toBe('no.such.key');
  });

  it('picks plural forms by the count', () => {
    expect([1, 2, 5].map((n) => t('en', 'count.cards', n))).toEqual(['1 card', '2 cards', '5 cards']);
    expect([1, 2, 5, 12, 22, 0].map((n) => t('pl', 'count.cards', n))).toEqual(['1 karta', '2 karty', '5 kart', '12 kart', '22 karty', '0 kart']);
  });

  it('writes relative dates in the UI language', () => {
    const now = Date.parse('2026-09-16T12:00:00Z');
    expect(formatAgo('en', '2026-09-14T12:00:00Z', now)).toBe('2 days ago');
    expect(formatAgo('pl', '2026-09-16T11:59:30Z', now)).toBe('teraz');
  });
});
