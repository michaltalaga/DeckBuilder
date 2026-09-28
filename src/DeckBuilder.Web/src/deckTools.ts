import * as api from './api';
import type { AiJobDto, DeckCardDto, DeckDto, DeckSource, WildcardsDto } from './types';
import type { Source } from './store';

// Helpers of the deck page's "How to play" and "Improve" tabs.

/** The deck as a card list: creatures, spells, lands, then basics. */
export function deckList(deck: DeckDto): DeckCardDto[] {
  return [
    ...deck.creatures.map((e) => ({ name: e.name, copies: e.copies })),
    ...deck.spells.map((e) => ({ name: e.name, copies: e.copies })),
    ...deck.lands.map((e) => ({ name: e.name, copies: e.copies })),
    ...deck.basics.map((b) => ({ name: b.name, copies: b.count })),
  ];
}

/** Where the owned copies come from, for the deck endpoints. */
export function deckSource(source: Source | null): DeckSource {
  if (!source) return {};
  return source.kind === 'text' ? { text: source.text, provider: source.provider } : { collectionIds: source.ids };
}

/** Formats played on MTG Arena, where missing cards are crafted with wildcards; null is any format. */
export function isArenaFormat(format: string | null): boolean {
  return format === null || format === 'standard' || format === 'historic' || format === 'timeless';
}

export const rarities = ['common', 'uncommon', 'rare', 'mythic'] as const;
export type Rarity = (typeof rarities)[number];

export const noWildcards: WildcardsDto = { common: 0, uncommon: 0, rare: 0, mythic: 0 };

export function wildcardTotal(w: WildcardsDto): number {
  return w.common + w.uncommon + w.rare + w.mythic;
}

/** A piece of Claude's text: plain text, a card named as [[Card Name]], or mana symbols such as {1}{W}. */
export type TextPart = string | { card: string } | { mana: string };

export function splitCardRefs(text: string): TextPart[] {
  const parts: TextPart[] = [];
  const pattern = /\[\[([^[\]]+)\]\]|((?:\{[0-9WUBRGCXSP/]{1,5}\})+)/g;
  let last = 0;
  for (const m of text.matchAll(pattern)) {
    if (m.index > last) parts.push(text.slice(last, m.index));
    parts.push(m[1] !== undefined ? { card: m[1] } : { mana: m[2] });
    last = m.index + m[0].length;
  }
  if (last < text.length) parts.push(text.slice(last));
  return parts;
}

/** Waits for a Claude job to finish, asking every few seconds; null when the server no longer knows it. */
export async function waitForJob(id: string, cancelled: () => boolean, intervalMs = 2500): Promise<AiJobDto | null> {
  for (;;) {
    await new Promise((resolve) => setTimeout(resolve, intervalMs));
    if (cancelled()) return null;
    const job = await api.aiJob(id);
    if (!job || job.status !== 'running') return job;
  }
}

/** Copies per card name of a list. */
export function copiesByName(cards: DeckCardDto[]): Map<string, number> {
  const map = new Map<string, number>();
  for (const c of cards) map.set(c.name, (map.get(c.name) ?? 0) + c.copies);
  return map;
}

/** Cards of <paramref name="after"/> that <paramref name="before"/> has fewer copies of, and the copies added. */
export function addedCards(before: DeckCardDto[], after: DeckCardDto[]): DeckCardDto[] {
  const had = copiesByName(before);
  const result: DeckCardDto[] = [];
  for (const [name, n] of copiesByName(after)) if (n > (had.get(name) ?? 0)) result.push({ name, copies: n - (had.get(name) ?? 0) });
  return result;
}
