import { describe, expect, it } from 'vitest';
import { dictionaries, t } from './i18n';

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
});
