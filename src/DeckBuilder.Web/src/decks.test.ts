import { describe, expect, it } from 'vitest';
import {
  addCopy,
  applyChange,
  changesFit,
  colorCode,
  commented,
  copyLimit,
  isBasicLand,
  planAfter,
  planWithChange,
  sameCards,
  suggestRound,
  withCopies,
  withLands,
} from './decks';
import { deckList } from './deckTools';
import type { ChangeDto, ChatMessageDto, DeckCardDto, DeckDto, DeckPlanDto, EntryDto } from './types';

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

describe('changes proposed in a conversation', () => {
  const plan: DeckPlanDto = { name: 'Dimir', pace: 'control', plan: 'Answer everything.', engine: [], lands: 24, notes: [{ name: 'Murder', roles: ['interaction'], why: 'kills' }] };

  it('keeps the deck its plan, noting what the card brought in does', () => {
    const swap = { ...change('Stab', 4, [{ name: 'Murder', copies: 4 }]), why: 'Cheaper removal.' };
    const cards = applyChange(deck, swap, isLand);
    const after = planWithChange(plan, swap, cards)!;
    expect(after.plan).toBe('Answer everything.');
    expect(after.notes).toEqual([{ name: 'Stab', roles: ['interaction'], why: 'Cheaper removal.' }]);
    // A deck without a plan gets none from a conversation.
    expect(planWithChange(null, swap, cards)).toBeNull();
  });

  it('compares decks by their copies of each card, in any order', () => {
    expect(sameCards(deck, [...deck].reverse())).toBe(true);
    expect(sameCards(deck, [...deck, { name: 'Opt', copies: 0 }])).toBe(true);
    expect(sameCards(deck, withCopies(deck, 'Swamp', 9))).toBe(false);
    expect(sameCards(deck, deck.slice(1))).toBe(false);
  });

  it('lets the changes of a reply be made while the deck is the one they were checked against', () => {
    const reply: ChatMessageDto = {
      role: 'claude',
      text: 'Two swaps.',
      at: '2026-10-24T12:00:00Z',
      changes: [change('Stab', 2, [{ name: 'Opt', copies: 2 }]), change('Island', 2, [{ name: 'Swamp', copies: 2 }])],
      deck,
      applied: [],
    };
    expect(changesFit(reply, deck)).toBe(true);
    // One change made: the deck is the one checked with that change, and the other change still fits.
    const afterFirst = applyChange(deck, reply.changes![0], isLand);
    expect(changesFit({ ...reply, applied: [0] }, afterFirst)).toBe(true);
    expect(changesFit(reply, afterFirst)).toBe(false);
    // Changed otherwise since: no change of the reply fits any more.
    expect(changesFit(reply, withCopies(deck, 'Murder', 3))).toBe(false);
    expect(changesFit({ ...reply, deck: null }, deck)).toBe(false);
  });
});

describe('comments on suggestions', () => {
  it('reads a round back with the changes made and the comments on them', () => {
    const changes = [change('Stab', 4), change('Murder', 2, [{ name: 'Opt', copies: 2 }]), change('Looter', 3)];
    const round = suggestRound(changes, [0], { 1: '  too slow ', 2: '   ' }, ' more removal ');
    expect(round).toEqual({
      changes: [
        { card: 'Stab', copies: 4, out: [], made: true, comment: null },
        { card: 'Murder', copies: 2, out: [{ name: 'Opt', copies: 2 }], made: false, comment: 'too slow' },
        { card: 'Looter', copies: 3, out: [], made: false, comment: null },
      ],
      comment: 'more removal',
    });
    expect(commented(round)).toBe(true);
  });

  it('has nothing to revise until the player comments', () => {
    const changes = [change('Stab', 4)];
    expect(commented(suggestRound(changes, [0], { 0: '  ' }, ' '))).toBe(false);
    expect(commented(suggestRound(changes, [], {}, 'cheaper'))).toBe(true);
    expect(commented(suggestRound(changes, [], { 0: 'no' }, ''))).toBe(true);
  });
});

describe('basic lands are cards of the deck like any other', () => {
  it('knows a basic land by its type line', () => {
    expect(['Basic Land — Plains', 'Basic Snow Land — Island', 'Basic Land'].every(isBasicLand)).toBe(true);
    expect(['Land — Gate', 'Legendary Land', 'Creature — Human Wizard', 'Instant'].some(isBasicLand)).toBe(false);
  });

  it('adds copies one at a time: up to 4 of a card, any number of a basic land', () => {
    expect(copyLimit(false)).toBe(4);
    expect(addCopy(deck, 'Opt', false).find((c) => c.name === 'Opt')?.copies).toBe(4);
    expect(addCopy(deck, 'Swamp', true).find((c) => c.name === 'Swamp')?.copies).toBe(11);
    expect(addCopy(deck, 'Island', true)).toEqual([...deck, { name: 'Island', copies: 1 }]);
    // Five copies kept from a pasted list are not cut by one more tap.
    expect(addCopy([{ name: 'Opt', copies: 5 }], 'Opt', false)).toEqual([{ name: 'Opt', copies: 5 }]);
    let many = deck;
    for (let i = 0; i < 100; i++) many = addCopy(many, 'Swamp', true);
    expect(many.find((c) => c.name === 'Swamp')?.copies).toBe(copyLimit(true));
  });

  it('sets the copies of a basic land like any card, and none takes it out', () => {
    expect(withCopies(deck, 'Swamp', 17).map((c) => `${c.copies} ${c.name}`)).toEqual(['4 Murder', '4 Opt', '2 Dismal Backwater', '17 Swamp']);
    expect(withCopies(deck, 'Swamp', 0).map((c) => c.name)).toEqual(['Murder', 'Opt', 'Dismal Backwater']);
  });

  it('adds a mana base to the lands the player set, never taking copies away', () => {
    const proposed = [
      { name: 'Dismal Backwater', copies: 4 },
      { name: 'Swamp', copies: 8 },
      { name: 'Island', copies: 8 },
    ];
    expect(withLands(deck, proposed).map((c) => `${c.copies} ${c.name}`)).toEqual(['4 Murder', '4 Opt', '4 Dismal Backwater', '10 Swamp', '8 Island']);
  });

  it('lists the deck with its basics among the lands', () => {
    const entry = (name: string, copies: number, typeLine: string): EntryDto => ({ name, copies, owned: copies, manaCost: '', typeLine, roles: [], why: '' });
    const shown = {
      creatures: [entry('Cave Bat', 4, 'Creature — Bat')],
      spells: [entry('Murder', 4, 'Instant')],
      lands: [entry('Dismal Backwater', 2, 'Land'), entry('Swamp', 12, 'Basic Land — Swamp')],
    } as DeckDto;
    expect(deckList(shown).map((c) => `${c.copies} ${c.name}`)).toEqual(['4 Cave Bat', '4 Murder', '2 Dismal Backwater', '12 Swamp']);
  });
});
