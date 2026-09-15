// Mana cost text ("{1}{W/U}{X}") to renderable symbols. Colored discs drawn in CSS, no external font.

export interface ManaSymbol {
  text: string;
  css: string;
  style?: Record<string, string>;
}

const fill: Record<string, string> = {
  W: '#f8f0d0',
  U: '#a9d4f5',
  B: '#c9bfc3',
  R: '#f4a99a',
  G: '#a8d8a0',
  C: '#d8d5cf',
  '2': '#d8d5cf',
};

export function parseManaCost(cost: string | null | undefined): ManaSymbol[] {
  if (!cost) return [];
  const slash = cost.indexOf('//');
  if (slash >= 0) cost = cost.slice(0, slash);
  const symbols: ManaSymbol[] = [];
  let pos = 0;
  while (pos < cost.length) {
    const open = cost.indexOf('{', pos);
    if (open < 0) break;
    const close = cost.indexOf('}', open + 1);
    if (close < 0) break;
    const raw = cost.slice(open + 1, close).toUpperCase();
    pos = close + 1;
    if (raw.length === 0) continue;

    if (/^\d+$/.test(raw)) {
      symbols.push({ text: raw, css: 'ms ms-n' });
      continue;
    }
    const parts = raw.split('/');
    const phyrexian = parts[parts.length - 1] === 'P';
    const colors = parts.filter((p) => p !== 'P');
    if (colors.length === 1) {
      const c = colors[0];
      let css: string;
      switch (c) {
        case 'W':
        case 'U':
        case 'B':
        case 'R':
        case 'G':
          css = 'ms ms-' + c.toLowerCase();
          break;
        case 'C':
          css = 'ms ms-c';
          break;
        case 'S':
          css = 'ms ms-s';
          break;
        case 'X':
        case 'Y':
        case 'Z':
          css = 'ms ms-x';
          break;
        default:
          css = 'ms ms-n';
      }
      symbols.push({ text: phyrexian ? 'Φ' : c, css: css + (phyrexian ? ' ms-p' : '') });
      continue;
    }
    if (colors.length >= 2) {
      const a = fill[colors[0][0]] ?? '#d8d5cf';
      const b = fill[colors[1][0]] ?? '#d8d5cf';
      symbols.push({ text: phyrexian ? 'Φ' : '', css: 'ms ms-hybrid' + (phyrexian ? ' ms-p' : ''), style: { '--h1': a, '--h2': b } });
    }
  }
  return symbols;
}
