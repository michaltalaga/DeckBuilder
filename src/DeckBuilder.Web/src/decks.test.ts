import { describe, expect, it } from 'vitest';
import { groupDecks, isDeckFiltered, matchesDeckFilter, noDeckFilter, type DeckColor } from './decks';
import type { RankedUnitDto } from './types';

function unit(archetypeId: string, name: string, colors: string, score: number, passesGate = true, summary = '', cards: string[] | null = null): RankedUnitDto {
  const components = { engine: 0, payoff: 0, fuel: 0, support: 0, depth: 0, mana: 0 };
  return { id: `${archetypeId}-${colors}`, archetypeId, name, description: '', colors, score, passesGate, failures: [], components, summary, cards };
}

// Ranked best first, as the API returns them.
const ranked = [
  unit('aristocrats', 'Aristocrats', 'B', 90, true, '19 Vampires · 5 payoffs', ['Blood Artist', 'Bloodghast']),
  unit('aristocrats', 'Aristocrats', 'WB', 80),
  unit('dragons', 'Dragons', 'R', 70, true, '', ['Shivan Dragon']),
  unit('aristocrats', 'Aristocrats', 'BR', 60),
  unit('dragons', 'Dragons', 'BR', 50),
  unit('elves', 'Elves', 'G', 40, false),
  unit('elves', 'Elves', 'BG', 30, false),
];

describe('deck filters', () => {
  it('keeps decks that play every chosen color', () => {
    const ids = (colors: DeckColor[]) => ranked.filter((u) => matchesDeckFilter(u, { ...noDeckFilter, colors })).map((u) => u.id);
    expect(ids([])).toHaveLength(ranked.length);
    expect(ids(['R'])).toEqual(['dragons-R', 'aristocrats-BR', 'dragons-BR']);
    expect(ids(['B', 'R'])).toEqual(['aristocrats-BR', 'dragons-BR']);
    expect(ids(['W', 'U'])).toEqual([]);
  });

  it('finds decks by theme name, summary or card, also with colors', () => {
    const ids = (query: string, colors: DeckColor[] = []) => ranked.filter((u) => matchesDeckFilter(u, { colors, query })).map((u) => u.id);
    expect(ids('dragon')).toEqual(['dragons-R', 'dragons-BR']);
    expect(ids('vampires')).toEqual(['aristocrats-B']);
    expect(ids('bloodghast')).toEqual(['aristocrats-B']);
    expect(ids('  shivan   dragon ')).toEqual(['dragons-R']);
    // Words match from their start: "ghast" starts no word of any deck.
    expect(ids('ghast')).toEqual([]);
    expect(ids('blood')).toEqual(['aristocrats-B']);
    expect(ids('dragon', ['B'])).toEqual(['dragons-BR']);
    expect(ids('')).toHaveLength(ranked.length);
    expect(isDeckFiltered(noDeckFilter)).toBe(false);
    expect(isDeckFiltered({ ...noDeckFilter, query: ' ' })).toBe(false);
    expect(isDeckFiltered({ ...noDeckFilter, query: 'cat' })).toBe(true);
  });
});

describe('deck groups', () => {
  it('makes one group per buildable archetype and one miss per other archetype', () => {
    const { groups, misses } = groupDecks(ranked);
    expect(groups.map((g) => [g.best.id, g.others.map((o) => o.id)])).toEqual([
      ['aristocrats-B', ['aristocrats-WB', 'aristocrats-BR']],
      ['dragons-R', ['dragons-BR']],
    ]);
    expect(misses.map((m) => m.id)).toEqual(['elves-G']);
  });

  it('leads a filtered group with the best variant that matches', () => {
    const { groups, misses } = groupDecks(ranked.filter((u) => matchesDeckFilter(u, { ...noDeckFilter, colors: ['B'] })));
    expect(groups.map((g) => [g.best.id, g.others.map((o) => o.id)])).toEqual([
      ['aristocrats-B', ['aristocrats-WB', 'aristocrats-BR']],
      ['dragons-BR', []],
    ]);
    expect(misses.map((m) => m.id)).toEqual(['elves-BG']);
  });
});
