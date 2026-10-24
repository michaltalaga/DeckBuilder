import { describe, expect, it } from 'vitest';
import { isBasicLand, ownedState } from './owned';

describe('owned copies', () => {
  it('compares the copies owned with the copies the deck plays', () => {
    expect(ownedState(2, 3, 'Instant')).toBe('enough');
    expect(ownedState(4, 4, 'Creature — Cat')).toBe('enough');
    expect(ownedState(4, 2, 'Creature — Cat')).toBe('short');
    expect(ownedState(1, 0, 'Land — Gate')).toBe('none');
    // A card not in the deck yet, as a search shows it.
    expect([ownedState(0, 3), ownedState(0, 0)]).toEqual(['enough', 'none']);
  });

  it('leaves basic lands out: a deck plays any number of them', () => {
    expect(['Basic Land — Plains', 'Basic Snow Land — Island', 'Basic Land'].map(isBasicLand)).toEqual([true, true, true]);
    expect(['Land — Gate', 'Legendary Land', 'Creature — Human Wizard // Creature — Human Insect', '', null, undefined].map(isBasicLand)).toEqual([
      false,
      false,
      false,
      false,
      false,
      false,
    ]);
    expect(ownedState(20, 0, 'Basic Land — Swamp')).toBeNull();
  });
});
