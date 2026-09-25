import { describe, expect, it } from 'vitest';
import { archetypesOf, groupDecks, isDeckFiltered, matchesDeckFilter, noDeckFilter, type DeckColor } from './decks';
import type { RankedUnitDto } from './types';

function unit(archetypeId: string, name: string, colors: string, score: number, passesGate = true): RankedUnitDto {
  const components = { engine: 0, payoff: 0, fuel: 0, support: 0, depth: 0, mana: 0 };
  return { id: `${archetypeId}-${colors}`, archetypeId, name, description: '', colors, score, passesGate, failures: [], components };
}

// Ranked best first, as the API returns them.
const ranked = [
  unit('aristocrats', 'Aristocrats', 'B', 90),
  unit('aristocrats', 'Aristocrats', 'WB', 80),
  unit('dragons', 'Dragons', 'R', 70),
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

  it('keeps one archetype, also with colors', () => {
    const ids = (archetype: string, colors: DeckColor[] = []) => ranked.filter((u) => matchesDeckFilter(u, { colors, archetype })).map((u) => u.id);
    expect(ids('dragons')).toEqual(['dragons-R', 'dragons-BR']);
    expect(ids('dragons', ['B'])).toEqual(['dragons-BR']);
    expect(isDeckFiltered(noDeckFilter)).toBe(false);
    expect(isDeckFiltered({ ...noDeckFilter, archetype: 'elves' })).toBe(true);
  });

  it('lists every archetype once, by name', () => {
    expect(archetypesOf(ranked)).toEqual([
      { id: 'aristocrats', name: 'Aristocrats' },
      { id: 'dragons', name: 'Dragons' },
      { id: 'elves', name: 'Elves' },
    ]);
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
