import { describe, expect, it } from 'vitest';
import { parseManaCost } from './mana';

describe('parseManaCost', () => {
  it('renders generic, colored, hybrid and X symbols', () => {
    const symbols = parseManaCost('{2}{W/U}{X}{G/P}');
    expect(symbols.map((s) => s.css)).toEqual(['ms ms-n', 'ms ms-hybrid', 'ms ms-x', 'ms ms-g ms-p']);
    expect(symbols[0].text).toBe('2');
    expect(symbols[1].style).toEqual({ '--h1': '#f8f0d0', '--h2': '#a9d4f5' });
    expect(symbols[3].text).toBe('Φ');
  });

  it('shows only the first half of a split cost', () => {
    expect(parseManaCost('{1}{R} // {1}{U}').map((s) => s.text)).toEqual(['1', 'R']);
  });

  it('ignores empty and malformed costs', () => {
    expect(parseManaCost('')).toEqual([]);
    expect(parseManaCost(null)).toEqual([]);
    expect(parseManaCost('{W}{')).toHaveLength(1);
  });
});
