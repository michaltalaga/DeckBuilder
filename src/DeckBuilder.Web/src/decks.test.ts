import { describe, expect, it } from 'vitest';
import { applyChange, colorCode, planAfter } from './decks';
import type { ChangeDto, DeckCardDto, DeckPlanDto } from './types';

const lands = new Set(['Swamp', 'Island', 'Dismal Backwater']);
const isLand = (name: string) => lands.has(name);

function change(name: string, copies: number, out: DeckCardDto[] = []): ChangeDto {
  return { card: { name, manaCost: '', typeLine: '' }, copies, owned: copies, craft: 0, rarity: 'common', out, roles: ['interaction'], why: '' };
}

const deck: DeckCardDto[] = [
  { name: 'Murder', copies: 4 },
  { name: 'Opt', copies: 4 },
  { name: 'Dismal Backwater', copies: 2 },
  { name: 'Swamp', copies: 10 },
];

describe('applying a change', () => {
  it('adds a new spell before the lands, and copies to a card the deck has', () => {
    expect(applyChange(deck, change('Stab', 4), isLand).map((c) => c.name)).toEqual(['Murder', 'Opt', 'Stab', 'Dismal Backwater', 'Swamp']);
    expect(applyChange(deck, change('Opt', 0), isLand).find((c) => c.name === 'Opt')?.copies).toBe(4);
    expect(applyChange([{ name: 'Opt', copies: 2 }], change('Opt', 2), isLand)).toEqual([{ name: 'Opt', copies: 4 }]);
  });

  it('takes out what the change replaces, dropping cards left with none', () => {
    const after = applyChange(deck, change('Hero’s Downfall', 4, [{ name: 'Murder', copies: 4 }]), isLand);
    expect(after.map((c) => `${c.copies} ${c.name}`)).toEqual(['4 Opt', '4 Hero’s Downfall', '2 Dismal Backwater', '10 Swamp']);
    const lands = applyChange(deck, change('Island', 2, [{ name: 'Swamp', copies: 2 }]), isLand);
    expect(lands.map((c) => `${c.copies} ${c.name}`)).toEqual(['4 Murder', '4 Opt', '2 Dismal Backwater', '2 Island', '8 Swamp']);
  });

  it('keeps the suggested plan with notes on the cards the deck plays', () => {
    const plan: DeckPlanDto = {
      name: 'Dimir',
      pace: 'control',
      plan: 'Answer everything.',
      engine: [],
      lands: 24,
      notes: [
        { name: 'Murder', roles: ['interaction'], why: 'kills' },
        { name: 'Stab', roles: ['interaction'], why: 'kills early' },
      ],
    };
    expect(planAfter(plan, deck).notes.map((n) => n.name)).toEqual(['Murder']);
  });

  it('orders colors as WUBRG', () => {
    expect(colorCode(['G', 'W', 'B', 'x', 'W'])).toBe('WBG');
    expect(colorCode('')).toBe('');
  });
});
