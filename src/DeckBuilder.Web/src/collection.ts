import type { CollectionCard } from './types';

// Browsing a collection on the device: filter, sort, group and export the cards the API returned.

/** Groups in the order deck lists use; a card's group is its main type (see CollectionsService.GroupOf). */
export const cardGroups = ['creature', 'planeswalker', 'battle', 'instant', 'sorcery', 'artifact', 'enchantment', 'land', 'other'] as const;

export type CardSort = 'type' | 'name' | 'mv' | 'color' | 'quantity';

export const cardSorts: CardSort[] = ['type', 'name', 'mv', 'color', 'quantity'];

/** W U B R G, C for colorless, M for two or more colors. */
export type ColorFilter = 'W' | 'U' | 'B' | 'R' | 'G' | 'C' | 'M';

export const colorFilters: ColorFilter[] = ['W', 'U', 'B', 'R', 'G', 'C', 'M'];

export interface CardFilter {
  query: string;
  /** A card matches when it matches any of the chosen colors; none chosen matches every card. */
  colors: ColorFilter[];
  /** One of cardGroups, or null for every type. */
  group: string | null;
}

export const noFilter: CardFilter = { query: '', colors: [], group: null };

export function isFiltered(filter: CardFilter): boolean {
  return filter.query.trim().length > 0 || filter.colors.length > 0 || filter.group !== null;
}

/** Lower case without diacritics, so "lim dul" finds Lim-Dûl and "aether" finds Æther. */
export function searchKey(text: string): string {
  return text
    .normalize('NFD')
    .replace(/\p{M}/gu, '')
    .replace(/æ/gi, 'ae')
    .toLowerCase()
    .replace(/[^\p{L}\p{N}]+/gu, ' ')
    .trim();
}

const keys = new WeakMap<CollectionCard, string>();

function cardKey(card: CollectionCard): string {
  let key = keys.get(card);
  if (key === undefined) {
    key = searchKey(`${card.name} ${card.typeLine}`);
    keys.set(card, key);
  }
  return key;
}

function matchesColor(card: CollectionCard, color: ColorFilter): boolean {
  if (color === 'C') return card.colors === 'C' || card.colors === '';
  if (color === 'M') return card.colors !== 'C' && card.colors.length > 1;
  return card.colors.includes(color);
}

/** Name or type line contains the query; any chosen color; the chosen type. */
export function matchesFilter(card: CollectionCard, filter: CardFilter): boolean {
  if (filter.group !== null && card.group !== filter.group) return false;
  if (filter.colors.length > 0 && !filter.colors.some((c) => matchesColor(card, c))) return false;
  const query = searchKey(filter.query);
  return query.length === 0 || cardKey(card).includes(query);
}

function compareNames(a: CollectionCard, b: CollectionCard): number {
  return a.name.localeCompare(b.name, 'en', { sensitivity: 'base' });
}

function groupRank(group: string): number {
  const i = (cardGroups as readonly string[]).indexOf(group);
  return i < 0 ? cardGroups.length : i;
}

/** WUBRG single colors first, then multicolor (by combination), then colorless. */
function colorRank(colors: string): [number, string] {
  if (colors === 'C' || colors === '') return [7, ''];
  if (colors.length > 1) return [6, colors];
  return ['WUBRG'.indexOf(colors), ''];
}

export function sortCards(cards: readonly CollectionCard[], sort: CardSort): CollectionCard[] {
  const sorted = [...cards];
  switch (sort) {
    case 'name':
      return sorted.sort(compareNames);
    case 'mv':
      return sorted.sort((a, b) => a.manaValue - b.manaValue || compareNames(a, b));
    case 'quantity':
      return sorted.sort((a, b) => b.quantity - a.quantity || compareNames(a, b));
    case 'color':
      return sorted.sort((a, b) => {
        const [ra, ca] = colorRank(a.colors);
        const [rb, cb] = colorRank(b.colors);
        return ra - rb || ca.localeCompare(cb) || compareNames(a, b);
      });
    case 'type':
    default:
      return sorted.sort((a, b) => groupRank(a.group) - groupRank(b.group) || compareNames(a, b));
  }
}

export interface CardSection {
  /** A group of cardGroups when sorted by type; null for one flat list. */
  group: string | null;
  cards: CollectionCard[];
}

/** Cards sorted by type come in one section per type; every other sort is one flat section. */
export function sectionCards(sorted: readonly CollectionCard[], sort: CardSort): CardSection[] {
  if (sort !== 'type') return [{ group: null, cards: [...sorted] }];
  const sections: CardSection[] = [];
  for (const card of sorted) {
    let section = sections[sections.length - 1];
    if (!section || section.group !== card.group) {
      section = { group: card.group, cards: [] };
      sections.push(section);
    }
    section.cards.push(card);
  }
  return sections;
}

export function countCopies(cards: readonly CollectionCard[]): number {
  return cards.reduce((n, c) => n + c.quantity, 0);
}

/** "4 Lightning Bolt" per line, by name: pastes into Moxfield, Archidekt and back into DeckBuilder. */
export function toTextList(cards: readonly CollectionCard[]): string {
  return sortCards(cards, 'name')
    .map((c) => `${c.quantity} ${c.name}`)
    .join('\n');
}

/** Count,Name CSV, by name. */
export function toCsv(cards: readonly CollectionCard[]): string {
  const quote = (value: string) => (/[",\r\n]/.test(value) ? `"${value.replace(/"/g, '""')}"` : value);
  const lines = sortCards(cards, 'name').map((c) => `${c.quantity},${quote(c.name)}`);
  return ['Count,Name', ...lines].join('\r\n') + '\r\n';
}

/** A file name from a collection name: letters, digits and dashes. */
export function fileName(name: string, extension: string): string {
  const base = searchKey(name).replace(/\s+/g, '-') || 'collection';
  return `${base}.${extension}`;
}
