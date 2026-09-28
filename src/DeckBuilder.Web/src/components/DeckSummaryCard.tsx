import { useT } from '../i18n';
import type { DeckDto, RankedUnitDto } from '../types';
import { CardName } from './CardPreview';
import ColorPips from './ColorPips';
import { Icon } from './Icons';

export default function DeckSummaryCard({ unit, deck, onOpen }: { unit: RankedUnitDto; deck: DeckDto | null; onOpen: (id: string) => void }) {
  const t = useT();
  const score = Math.round(unit.score);
  // Highlights read "4× Regal Caracal": the card names show the card on hover.
  const highlights =
    deck && deck.highlights.length > 0
      ? deck.highlights.map((h, i) => {
          const m = /^(\d+× )(.+)$/.exec(h);
          return (
            <span key={i}>
              {i > 0 && ', '}
              {m ? (
                <>
                  {m[1]}
                  <CardName name={m[2]} />
                </>
              ) : (
                h
              )}
            </span>
          );
        })
      : unit.description;
  return (
    <button type="button" className="paper deck-card" onClick={() => onOpen(unit.id)}>
      <div className="score-ring" style={{ '--p': score } as React.CSSProperties}>
        <span>{score}</span>
      </div>
      <div className="deck-card-main">
        <div className="row gap-2">
          <span className="deck-card-title">{unit.name}</span>
          <ColorPips colors={unit.colors} />
        </div>
        <div className="muted small">
          {t(unit.passesGate ? 'decks.synergy' : 'decks.feasibility')} {score}
          {unit.summary ? (
            <>
              {' · '}
              {unit.summary}
            </>
          ) : (
            deck && (
              <>
                {' · '}
                {t('decks.coherence')} {Math.round(deck.coherence)} · {deck.landCount} {t('decks.lands')}
              </>
            )
          )}
        </div>
        <div className="ellipsis">{highlights}</div>
      </div>
      <Icon name="chevron" className="muted" />
    </button>
  );
}
