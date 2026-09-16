import { useEffect, useState } from 'react';
import { toast } from '../actions';
import { useT } from '../i18n';
import { useAppState } from '../store';
import type { CollectionCard } from '../types';
import type { CollectionEditor } from '../useCollectionEditor';
import { Icon } from './Icons';
import ManaCost from './ManaCost';
import QuantityStepper from './QuantityStepper';
import Sheet from './Sheet';

/** One card of a collection: the image, copies, moving copies to another collection, removing it. */
export default function CollectionCardSheet({
  card,
  editor,
  onRemove,
  onClose,
}: {
  card: CollectionCard | null;
  editor: CollectionEditor;
  onRemove: (card: CollectionCard) => void;
  onClose: () => void;
}) {
  const s = useAppState();
  const t = useT();
  const [back, setBack] = useState(false);
  const [target, setTarget] = useState('');
  const [moveCount, setMoveCount] = useState(1);
  const [moving, setMoving] = useState(false);

  const cardId = card?.id ?? null;
  const collectionId = editor.detail?.id ?? '';
  const others = (s.collections ?? []).filter((c) => c.id !== collectionId);

  // Reset when another card opens, not on every quantity change.
  useEffect(() => {
    setBack(false);
    setMoving(false);
    setMoveCount(card?.quantity ?? 1);
    setTarget((current) => (others.some((c) => c.id === current) ? current : (others[0]?.id ?? '')));
  }, [cardId]);

  async function move() {
    if (!card || !target || moving) return;
    const destination = others.find((c) => c.id === target);
    const count = Math.max(1, Math.min(card.quantity, moveCount));
    setMoving(true);
    try {
      const left = await editor.move(card, target, count);
      toast(t('card.moved', count, card.name, destination?.name ?? ''), 'success');
      if (left) setMoveCount(left.quantity);
      else onClose();
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    } finally {
      setMoving(false);
    }
  }

  const image = back ? card?.imageBack : card?.imageLarge;
  return (
    <Sheet open={card !== null} onClose={onClose} title={card?.name ?? ''}>
      {card && (
        <>
          <div className="card-sheet">
            <div className="card-sheet-image">
              {image ? <img className="card-image" src={image} alt={card.name} decoding="async" crossOrigin="anonymous" /> : <div className="card-image placeholder">{card.name}</div>}
              {card.imageBack && (
                <div className="center mt-1">
                  <button type="button" className="btn btn-text btn-small" onClick={() => setBack((b) => !b)}>
                    <Icon name="flip" size={16} />
                    {t('card.flip')}
                  </button>
                </div>
              )}
            </div>
            <div className="card-sheet-info">
              <p className="mb-2">
                <ManaCost cost={card.manaCost} /> {card.manaCost && '·'} {card.typeLine}
              </p>

              <div className="setting-row">
                <span>{t('card.copies.here')}</span>
                <QuantityStepper value={card.quantity} min={1} name={card.name} onChange={(q) => editor.setQuantity(card, q)} />
              </div>

              <h3 className="subtitle mt-3 mb-1">{t('card.move')}</h3>
              {others.length === 0 ? (
                <p className="muted small">{t('card.move.none')}</p>
              ) : (
                <form
                  className="field-row"
                  onSubmit={(e) => {
                    e.preventDefault();
                    void move();
                  }}
                >
                  <input
                    className="input qty-input"
                    type="number"
                    min={1}
                    max={card.quantity}
                    value={moveCount}
                    onChange={(e) => setMoveCount(Number(e.target.value) || 1)}
                    aria-label={t('collection.copies')}
                  />
                  <select className="select grow" value={target} onChange={(e) => setTarget(e.target.value)} aria-label={t('card.move.to')}>
                    {others.map((c) => (
                      <option key={c.id} value={c.id}>
                        {c.name}
                      </option>
                    ))}
                  </select>
                  <button type="submit" className="btn btn-outlined" disabled={moving || !target}>
                    <Icon name="move" size={18} />
                    {t('card.move.go')}
                  </button>
                </form>
              )}

              <div className="wrap gap-2 mt-4">
                <button type="button" className="btn btn-text btn-error" onClick={() => onRemove(card)}>
                  <Icon name="trash" size={18} />
                  {t('card.remove')}
                </button>
                <a className="btn btn-text" href={`https://scryfall.com/search?q=${encodeURIComponent(`!"${card.name}"`)}`} target="_blank" rel="noopener noreferrer">
                  <Icon name="external" size={18} />
                  Scryfall
                </a>
              </div>
            </div>
          </div>
        </>
      )}
    </Sheet>
  );
}
