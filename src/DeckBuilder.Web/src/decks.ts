import type { RankedUnitDto } from './types';

// The Decks page: the ranked deck variants of an analysis (themes found in the cards, and the plans), narrowed by color and
// by a search over theme names and the cards in each deck, one card per theme.

export const deckColors = ['W', 'U', 'B', 'R', 'G'] as const;

export type DeckColor = (typeof deckColors)[number];

export interface DeckFilter {
  /** A deck matches when it plays every chosen color; none chosen matches every deck. */
  colors: DeckColor[];
  /** Words that must each start a word of the deck's name, description, summary or card names; empty matches every deck. */
  query: string;
}

export const noDeckFilter: DeckFilter = { colors: [], query: '' };

export function isDeckFiltered(filter: DeckFilter): boolean {
  return filter.colors.length > 0 || filter.query.trim().length > 0;
}

export function matchesDeckFilter(unit: RankedUnitDto, filter: DeckFilter): boolean {
  if (!filter.colors.every((c) => unit.colors.includes(c))) return false;
  const wanted = searchWords(filter.query);
  if (wanted.length === 0) return true;
  const words = searchWords([unit.name, unit.description, unit.summary, ...(unit.cards ?? [])].join(' '));
  return wanted.every((w) => words.some((word) => word.startsWith(w)));
}

/** Lower-case words without accents or punctuation, so "Jötun" matches "jotun". */
function searchWords(text: string): string[] {
  return text
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .toLowerCase()
    .split(/[^\p{L}\p{N}+/]+/u)
    .filter((w) => w.length > 0);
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

