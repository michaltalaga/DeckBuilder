import { useEffect, useRef, useState } from 'react';
import { copyLimit, isBasicLand } from '../decks';
import { useT } from '../i18n';
import type { EntryDto } from '../types';
import { Icon } from './Icons';
import ManaCost from './ManaCost';
import OwnedNote from './OwnedNote';
import QuantityStepper from './QuantityStepper';

/**
 * A card at full size with its copies and the copies the player owns. `copies` are the deck's own copies when it plays the card;
 * with `onCopies` they are changed here as on the card's row.
 */
export default function CardDialog({
  entry,
  onClose,
  copies,
  onCopies,
}: {
  entry: EntryDto | null;
  onClose: () => void;
  copies?: number;
  onCopies?: (copies: number) => void;
}) {
  const t = useT();
  const ref = useRef<HTMLDialogElement>(null);
  const [back, setBack] = useState(false);

  useEffect(() => {
    const dialog = ref.current;
    if (!dialog) return;
    if (entry && !dialog.open) dialog.showModal();
    if (!entry && dialog.open) dialog.close();
    setBack(false);
  }, [entry]);

  const image = back ? entry?.imageBack : entry?.imageLarge;
  return (
    <dialog
      ref={ref}
      className="dialog"
      onClose={onClose}
      onClick={(e) => {
        if (e.target === ref.current) ref.current?.close();
      }}
    >
      {entry && (
        <div className="dialog-body">
          <div className="dialog-head">
            <h2 className="dialog-title">{entry.name}</h2>
            <button type="button" className="btn btn-icon" aria-label={t('card.close')} onClick={() => ref.current?.close()}>
              <Icon name="close" />
            </button>
          </div>
          {image && <img className="card-image" src={image} alt={entry.name} decoding="async" crossOrigin="anonymous" />}
          {entry.imageBack && (
            <div className="center mt-2">
              <button type="button" className="btn btn-text" onClick={() => setBack((b) => !b)}>
                <Icon name="flip" size={18} />
                {t('card.flip')}
              </button>
            </div>
          )}
          <p className="mt-3">
            {entry.manaCost && (
              <>
                <ManaCost cost={entry.manaCost} /> ·{' '}
              </>
            )}
            {entry.typeLine}
          </p>
          <div className="dialog-copies">
            {onCopies && copies !== undefined ? (
              <QuantityStepper value={copies} min={0} max={copyLimit(isBasicLand(entry.typeLine))} name={entry.name} onChange={onCopies} />
            ) : (
              <span className="muted small">×{entry.copies}</span>
            )}
            {isBasicLand(entry.typeLine) ? (
              <span className="muted small">{t('card.basic')}</span>
            ) : (
              <OwnedNote copies={copies ?? entry.copies} owned={entry.owned} typeLine={entry.typeLine} />
            )}
          </div>
          {entry.roles.length > 0 && (
            <div className="wrap gap-1 mt-3">
              {entry.roles.map((r) => (
                <span key={r} className="role-chip">
                  {t('role.' + r)}
                </span>
              ))}
            </div>
          )}
          {entry.why && <p className="mt-2">{entry.why}</p>}
        </div>
      )}
    </dialog>
  );
}
