import type { RankedUnitDto } from './types';

// The Decks page: the ranked archetype variants of an analysis, narrowed by color and archetype, one card per archetype.

export const deckColors = ['W', 'U', 'B', 'R', 'G'] as const;

export type DeckColor = (typeof deckColors)[number];

export interface DeckFilter {
  /** A deck matches when it plays every chosen color; none chosen matches every deck. */
  colors: DeckColor[];
  /** An archetype id, or null for every archetype. */
  archetype: string | null;
}

export const noDeckFilter: DeckFilter = { colors: [], archetype: null };

export function isDeckFiltered(filter: DeckFilter): boolean {
  return filter.colors.length > 0 || filter.archetype !== null;
}

export function matchesDeckFilter(unit: RankedUnitDto, filter: DeckFilter): boolean {
  if (filter.archetype !== null && unit.archetypeId !== filter.archetype) return false;
  return filter.colors.every((c) => unit.colors.includes(c));
}

export interface DeckGroup {
  best: RankedUnitDto;
  /** The archetype's other buildable color variants. */
  others: RankedUnitDto[];
}

/**
 * One group per archetype that has a buildable variant, led by its best one; each archetype with none is a miss,
 * shown by its best variant. The units come ranked, best first.
 */
export function groupDecks(ranked: readonly RankedUnitDto[]): { groups: DeckGroup[]; misses: RankedUnitDto[] } {
  const groups: DeckGroup[] = [];
  const byArchetype = new Map<string, DeckGroup>();
  for (const r of ranked) {
    if (!r.passesGate) continue;
    const group = byArchetype.get(r.archetypeId);
    if (group) group.others.push(r);
    else {
      const g: DeckGroup = { best: r, others: [] };
      byArchetype.set(r.archetypeId, g);
      groups.push(g);
    }
  }
  const misses: RankedUnitDto[] = [];
  const seen = new Set<string>();
  for (const r of ranked) {
    if (r.passesGate || byArchetype.has(r.archetypeId) || seen.has(r.archetypeId)) continue;
    seen.add(r.archetypeId);
    misses.push(r);
  }
  return { groups, misses };
}

/** Every archetype of the analysis once, by name. */
export function archetypesOf(ranked: readonly RankedUnitDto[]): { id: string; name: string }[] {
  const names = new Map<string, string>();
  for (const r of ranked) if (!names.has(r.archetypeId)) names.set(r.archetypeId, r.name);
  return [...names].map(([id, name]) => ({ id, name })).sort((a, b) => a.name.localeCompare(b.name));
}
