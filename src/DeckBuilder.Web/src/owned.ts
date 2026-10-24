// The copies of a card the player owns against the copies a deck plays.

import { isBasicLand } from './decks';

/** Enough copies owned for the deck's, fewer, or none at all. */
export type OwnedState = 'enough' | 'short' | 'none';

export { isBasicLand };

/** How the copies owned compare with the copies the deck plays; null for basic lands, which need no owning. */
export function ownedState(copies: number, owned: number, typeLine?: string | null): OwnedState | null {
  if (isBasicLand(typeLine)) return null;
  if (owned <= 0) return 'none';
  return owned < copies ? 'short' : 'enough';
}
