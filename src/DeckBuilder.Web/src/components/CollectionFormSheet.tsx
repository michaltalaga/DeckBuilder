import { useEffect, useState } from 'react';
import { useT } from '../i18n';
import { collectionKinds } from '../types';
import { Icon, kindIcon } from './Icons';
import Sheet from './Sheet';

/** Name and kind of a collection: creates a new one or renames an existing one. */
export default function CollectionFormSheet({
  open,
  title,
  submitLabel,
  initialName = '',
  initialKind = 'binder',
  onSubmit,
  onClose,
}: {
  open: boolean;
  title: string;
  submitLabel: string;
  initialName?: string;
  initialKind?: string;
  /** Resolves when saved; a thrown error keeps the sheet open. */
  onSubmit: (name: string, kind: string) => Promise<void>;
  onClose: () => void;
}) {
  const t = useT();
  const [name, setName] = useState(initialName);
  const [kind, setKind] = useState(initialKind);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!open) return;
    setName(initialName);
    setKind(initialKind);
    setBusy(false);
  }, [open, initialName, initialKind]);

  async function submit() {
    const trimmed = name.trim();
    if (!trimmed || busy) return;
    setBusy(true);
    try {
      await onSubmit(trimmed, kind);
    } finally {
      setBusy(false);
    }
  }

  return (
    <Sheet open={open} onClose={onClose} title={title}>
      <form
        onSubmit={(e) => {
          e.preventDefault();
          void submit();
        }}
      >
        <label className="field">
          <span>{t('collections.name')}</span>
          <input className="input full" value={name} maxLength={100} onChange={(e) => setName(e.target.value)} placeholder={t('collections.name.placeholder')} data-autofocus required />
        </label>
        <fieldset className="field kind-choice">
          <legend>{t('collections.kind')}</legend>
          {collectionKinds.map((k) => (
            <label key={k} className={`kind-option${kind === k ? ' selected' : ''}`}>
              <input type="radio" name="kind" value={k} checked={kind === k} onChange={() => setKind(k)} />
              <Icon name={kindIcon(k)} size={18} />
              <span className="kind-text">
                <span className="kind-name">{t('kind.' + k)}</span>
                <span className="muted small">{t('kind.' + k + '.hint')}</span>
              </span>
            </label>
          ))}
        </fieldset>
        <div className="sheet-actions">
          <button type="button" className="btn btn-text" onClick={onClose}>
            {t('collection.cancel')}
          </button>
          <button type="submit" className="btn btn-filled" disabled={busy || name.trim().length === 0}>
            {submitLabel}
          </button>
        </div>
      </form>
    </Sheet>
  );
}
