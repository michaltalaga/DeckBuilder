import type { ChangeDto, DeckCardDto, DeckPlanDto } from './types';

// Decks the player keeps: their colors, and the changes Claude suggests made one at a time.

export const deckColors = ['W', 'U', 'B', 'R', 'G'] as const;

export type DeckColor = (typeof deckColors)[number];

export const basicLands = ['Plains', 'Island', 'Swamp', 'Mountain', 'Forest', 'Wastes'];

/** Whether a type line is a basic land's ("Basic Land — Plains", "Basic Snow Land — Island"): a deck may play any number of it. */
export function isBasicLand(typeLine: string | null | undefined): boolean {
  const supertypes = (typeLine ?? '').split('//')[0].split('—')[0];
  return /\bBasic\b/.test(supertypes) && /\bLand\b/.test(supertypes);
}

/** Copies of a card a deck may play: 4, or of a basic land as many as a deck holds. */
export function copyLimit(basic: boolean): number {
  return basic ? 60 : 4;
}

/** The list with one more copy of the card, as far as the copies a deck may play go; a card new to the list comes last. */
export function addCopy(cards: DeckCardDto[], name: string, basic: boolean): DeckCardDto[] {
  if (!cards.some((c) => c.name === name)) return [...cards, { name, copies: 1 }];
  return cards.map((c) => (c.name === name ? { ...c, copies: Math.max(c.copies, Math.min(copyLimit(basic), c.copies + 1)) } : c));
}

/** The list with the card at these copies; none takes it out. */
export function withCopies(cards: DeckCardDto[], name: string, copies: number): DeckCardDto[] {
  return copies <= 0 ? cards.filter((c) => c.name !== name) : cards.map((c) => (c.name === name ? { ...c, copies } : c));
}

/**
 * The list with the lands of a mana base the app proposed: the cards it has keep their place and their copies, more where the mana base
 * adds some, never fewer; lands new to it come last.
 */
export function withLands(cards: DeckCardDto[], lands: DeckCardDto[]): DeckCardDto[] {
  const proposed = new Map(lands.map((l) => [l.name, l.copies]));
  const kept = cards.map((c) => ({ ...c, copies: Math.max(c.copies, proposed.get(c.name) ?? 0) }));
  return [...kept, ...lands.filter((l) => !cards.some((c) => c.name === l.name)).map((l) => ({ name: l.name, copies: l.copies }))];
}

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
