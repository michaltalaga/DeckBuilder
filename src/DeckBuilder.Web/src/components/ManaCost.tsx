import type { CSSProperties } from 'react';
import { parseManaCost } from '../mana';

export default function ManaCost({ cost }: { cost: string | null | undefined }) {
  const symbols = parseManaCost(cost);
  if (symbols.length === 0) return null;
  return (
    <span className="mana-cost" aria-label={cost ?? ''}>
      {symbols.map((s, i) => (
        <span key={i} className={s.css} style={s.style as CSSProperties | undefined}>
          {s.text}
        </span>
      ))}
    </span>
  );
}
