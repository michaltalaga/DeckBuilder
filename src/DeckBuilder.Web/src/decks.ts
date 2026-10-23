import type { ChangeDto, DeckCardDto, DeckPlanDto } from './types';

// Decks the player keeps: their colors, and the changes Claude suggests made one at a time.

export const deckColors = ['W', 'U', 'B', 'R', 'G'] as const;

export type DeckColor = (typeof deckColors)[number];

export const basicLands = ['Plains', 'Island', 'Swamp', 'Mountain', 'Forest', 'Wastes'];

/** The colors of a WUBRG code in WUBRG order, without repeats or other letters. */
export function colorCode(colors: Iterable<string>): string {
  const picked = new Set(colors);
  return deckColors.filter((c) => picked.has(c)).join('');
}

/**
 * The list with one change made: the copies it takes out gone (a card left with none drops out), the card it brings in added to its
 * copies, or as a new card before the lands when it is a spell, before the basics when it is a land.
 */
export function applyChange(cards: DeckCardDto[], change: ChangeDto, isLand: (name: string) => boolean): DeckCardDto[] {
  const out = new Map(change.out.map((c) => [c.name, c.copies]));
  const result = cards.map((c) => ({ ...c, copies: c.copies - (out.get(c.name) ?? 0) })).filter((c) => c.copies > 0);
  const name = change.card.name;
  const present = result.find((c) => c.name === name);
  if (present) {
    present.copies += change.copies;
    return result;
  }
  const land = isLand(name);
  const at = land ? result.findIndex((c) => basicLands.includes(c.name)) : result.findIndex((c) => isLand(c.name));
  result.splice(at < 0 ? result.length : at, 0, { name, copies: change.copies });
  return result;
}

/**
 * The plan to keep with a deck after a change Claude suggested: the suggestion's plan (it describes the deck after its changes), with
 * notes on the cards the deck now plays only.
 */
export function planAfter(suggested: DeckPlanDto, cards: DeckCardDto[]): DeckPlanDto {
  const names = new Set(cards.map((c) => c.name));
  return { ...suggested, notes: suggested.notes.filter((n) => names.has(n.name)) };
}
