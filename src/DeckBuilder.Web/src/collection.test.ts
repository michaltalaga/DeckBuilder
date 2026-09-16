import { describe, expect, it } from 'vitest';
import { fileName, matchesFilter, noFilter, searchKey, sectionCards, sortCards, toCsv, toTextList } from './collection';
import type { CollectionCard } from './types';

let nextId = 1;

function card(name: string, group: string, colors: string, manaValue: number, quantity = 1, typeLine = ''): CollectionCard {
  return { id: nextId++, name, group, colors, manaValue, quantity, manaCost: '', typeLine };
}

const bolt = card('Lightning Bolt', 'instant', 'R', 1, 4, 'Instant');
const seer = card('Viscera Seer', 'creature', 'B', 1, 2, 'Creature — Vampire Wizard');
const vault = card('Lim-Dûl’s Vault', 'instant', 'UB', 2, 1, 'Instant');
const signet = card('Arcane Signet', 'artifact', 'C', 2, 3, 'Artifact');
const artist = card('Blood Artist', 'creature', 'B', 2, 1, 'Creature — Vampire');
const fountain = card('Hallowed Fountain', 'land', 'WU', 0, 2, 'Land — Plains Island');
const all = [bolt, seer, vault, signet, artist, fountain];

describe('collection filters', () => {
  it('matches names and type lines without case or diacritics', () => {
    expect(all.filter((c) => matchesFilter(c, { ...noFilter, query: 'lim dul' }))).toEqual([vault]);
    expect(all.filter((c) => matchesFilter(c, { ...noFilter, query: 'VAMPIRE' }))).toEqual([seer, artist]);
    expect(searchKey('Æther Vial')).toBe('aether vial');
  });

  it('keeps cards of any chosen color, colorless and multicolor', () => {
    const names = (colors: ('W' | 'U' | 'B' | 'R' | 'G' | 'C' | 'M')[]) => all.filter((c) => matchesFilter(c, { ...noFilter, colors })).map((c) => c.name);
    expect(names(['R'])).toEqual(['Lightning Bolt']);
    expect(names(['U'])).toEqual(['Lim-Dûl’s Vault', 'Hallowed Fountain']);
    expect(names(['C'])).toEqual(['Arcane Signet']);
    expect(names(['M'])).toEqual(['Lim-Dûl’s Vault', 'Hallowed Fountain']);
    expect(names(['R', 'C'])).toEqual(['Lightning Bolt', 'Arcane Signet']);
  });

  it('filters by type group', () => {
    expect(all.filter((c) => matchesFilter(c, { ...noFilter, group: 'creature' }))).toEqual([seer, artist]);
  });
});

describe('collection sorting', () => {
  it('sorts by type in deck list order, then by name', () => {
    expect(sortCards(all, 'type').map((c) => c.name)).toEqual(['Blood Artist', 'Viscera Seer', 'Lightning Bolt', 'Lim-Dûl’s Vault', 'Arcane Signet', 'Hallowed Fountain']);
  });

  it('sorts by mana value, color and copies', () => {
    expect(sortCards(all, 'mv').map((c) => c.name)).toEqual(['Hallowed Fountain', 'Lightning Bolt', 'Viscera Seer', 'Arcane Signet', 'Blood Artist', 'Lim-Dûl’s Vault']);
    expect(sortCards(all, 'color').map((c) => c.name)).toEqual(['Blood Artist', 'Viscera Seer', 'Lightning Bolt', 'Lim-Dûl’s Vault', 'Hallowed Fountain', 'Arcane Signet']);
    expect(sortCards(all, 'quantity').map((c) => c.quantity)).toEqual([4, 3, 2, 2, 1, 1]);
  });

  it('makes one section per type only when sorted by type', () => {
    const sections = sectionCards(sortCards(all, 'type'), 'type');
    expect(sections.map((s) => [s.group, s.cards.length])).toEqual([
      ['creature', 2],
      ['instant', 2],
      ['artifact', 1],
      ['land', 1],
    ]);
    expect(sectionCards(sortCards(all, 'name'), 'name')).toHaveLength(1);
  });
});

describe('collection export', () => {
  it('writes a text list and a CSV by name', () => {
    expect(toTextList([seer, bolt])).toBe('4 Lightning Bolt\n2 Viscera Seer');
    const quoted = card('Borrowing 100,000 Arrows', 'sorcery', 'U', 3, 2);
    expect(toCsv([bolt, quoted])).toBe('Count,Name\r\n2,"Borrowing 100,000 Arrows"\r\n4,Lightning Bolt\r\n');
    expect(fileName('Angels & Demons!', 'csv')).toBe('angels-demons.csv');
  });
});
