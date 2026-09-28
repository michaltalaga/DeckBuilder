import { useEffect, useRef, useState } from 'react';
import { useT } from '../i18n';
import type { EntryDto } from '../types';
import { Icon } from './Icons';
import ManaCost from './ManaCost';

export default function CardDialog({ entry, onClose }: { entry: EntryDto | null; onClose: () => void }) {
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
            <ManaCost cost={entry.manaCost} /> · {entry.typeLine}
          </p>
          <p className="muted small">
            ×{entry.copies} ({entry.owned} {t('card.owned')})
          </p>
          {entry.role ? (
            <h3 className="subtitle mt-3">
              {t('card.role')}: {t('role.' + entry.role)}
            </h3>
          ) : (
            <div className="mt-3" />
          )}
          <p>{entry.reason}</p>
          {entry.picks.length > 0 && (
            <>
              <h3 className="subtitle mt-3">{t('card.picks')}</h3>
              <ol className="picks">
                {entry.picks.map((p, i) => (
                  <li key={i}>{p}</li>
                ))}
              </ol>
            </>
          )}
          {entry.tags.length > 0 && (
            <>
              <h3 className="subtitle mt-3">{t('card.tags')}</h3>
              <div className="wrap gap-1">
                {entry.tags.map((tag, i) => (
                  <span key={i} className="chip chip-default chip-outlined" title={tag.provenance}>
                    {tag.name}
                  </span>
                ))}
              </div>
            </>
          )}
        </div>
      )}
    </dialog>
  );
}
