import { useEffect, useState } from 'react';
import { syncCollectionFromArena, toast } from '../actions';
import { ApiError } from '../api';
import { useT } from '../i18n';
import type { ImportResult } from '../types';
import type { CollectionEditor } from '../useCollectionEditor';
import { Icon } from './Icons';
import MatchReportView from './MatchReportView';
import Sheet from './Sheet';
import { Alert, Progress } from './Ui';

/**
 * Sync a collection with MTG Arena running on this computer: its cards become the Arena collection. A collection with cards asks
 * first, since they are replaced; an empty one syncs as the sheet opens. Then the sheet shows what matched.
 */
export default function ArenaSyncSheet({ open, editor, onClose }: { open: boolean; editor: CollectionEditor; onClose: () => void }) {
  const t = useT();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [result, setResult] = useState<ImportResult | null>(null);

  const detail = editor.detail;
  const cardCount = detail?.cardCount ?? 0;

  async function sync() {
    if (!detail) return;
    setBusy(true);
    setError(null);
    try {
      const r = await syncCollectionFromArena(detail.id);
      if (!r) {
        setError('arena-empty');
        return;
      }
      editor.replace(r.collection);
      setResult(r);
      toast(t('sync.done', t('count.cards', r.report.matchedCards), t('count.copies', r.report.matchedCopies)), 'success');
    } catch (e) {
      // The API names why MTG Arena could not be read ('arena-not-running', …).
      setError(e instanceof ApiError && e.status === 422 && e.message.startsWith('arena-') ? e.message : 'api');
    } finally {
      setBusy(false);
    }
  }

  useEffect(() => {
    if (!open) return;
    setError(null);
    setResult(null);
    // Nothing to replace: no need to ask.
    if (cardCount === 0) void sync();
    // Only when the sheet opens; the sync itself changes the card count.
  }, [open]);

  return (
    <Sheet open={open} onClose={onClose} title={t('sync.title', detail?.name ?? '')}>
      {result ? (
        <>
          <MatchReportView report={result.report} parsed={result.parsed} />
          <div className="sheet-actions">
            <button type="button" className="btn btn-filled" onClick={onClose}>
              {t('import.done')}
            </button>
          </div>
        </>
      ) : (
        <>
          <p className="muted small mb-2">{t('collection.arena.sync.hint')}</p>
          {cardCount > 0 && <p className="mb-2">{t('sync.replace', t('count.cards', cardCount))}</p>}
          {busy && (
            <>
              <Progress className="mt-3 mb-1" />
              <p className="muted small">{t('sync.running')}</p>
            </>
          )}
          {error && (
            <Alert severity="warning" className="mt-3">
              {t('collection.error.' + error)}
            </Alert>
          )}
          <div className="sheet-actions">
            <button type="button" className="btn btn-text" onClick={onClose}>
              {t('collection.cancel')}
            </button>
            <button type="button" className="btn btn-filled" onClick={() => void sync()} disabled={busy}>
              <Icon name="gamepad" size={18} />
              {error ? t('sync.retry') : t('sync.run')}
            </button>
          </div>
        </>
      )}
    </Sheet>
  );
}
