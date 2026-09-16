import { useEffect, useState, type ChangeEvent } from 'react';
import { importArenaIntoCollection, importIntoCollection, toast } from '../actions';
import { ApiError } from '../api';
import { useT } from '../i18n';
import type { ImportMode, ImportResult } from '../types';
import type { CollectionEditor } from '../useCollectionEditor';
import { Icon } from './Icons';
import MatchReportView from './MatchReportView';
import Sheet from './Sheet';
import { Alert, Progress } from './Ui';

/** Import an export file, a pasted list or Arena logs into a collection, then show what matched. */
export default function ImportSheet({ open, editor, onClose }: { open: boolean; editor: CollectionEditor; onClose: () => void }) {
  const t = useT();
  const [mode, setMode] = useState<ImportMode>('merge');
  const [pasted, setPasted] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [result, setResult] = useState<ImportResult | null>(null);

  const detail = editor.detail;
  const hasCards = (detail?.cardCount ?? 0) > 0;

  useEffect(() => {
    if (!open) return;
    setMode('merge');
    setPasted('');
    setBusy(false);
    setError(null);
    setResult(null);
  }, [open]);

  async function run(read: () => Promise<ImportResult | null>, emptyError: string, failError: string) {
    setBusy(true);
    setError(null);
    setResult(null);
    try {
      const r = await read();
      if (!r) {
        setError(emptyError);
        return;
      }
      editor.replace(r.collection);
      setResult(r);
      setPasted('');
      toast(t('collection.imported', r.report.matchedCards, r.report.matchedCopies), 'success');
    } catch (e) {
      setError(e instanceof ApiError && e.status === 422 ? e.message : failError);
    } finally {
      setBusy(false);
    }
  }

  function importText(text: string) {
    if (!detail) return;
    // An empty collection has nothing to keep, so it offers no choice of mode.
    return run(() => importIntoCollection(detail.id, text, null, hasCards ? mode : 'replace'), 'empty', 'api');
  }

  async function onFile(e: ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (file) await importText(await file.text());
  }

  async function onArenaFiles(e: ChangeEvent<HTMLInputElement>) {
    const files = Array.from(e.target.files ?? []);
    e.target.value = '';
    if (files.length === 0 || !detail) return;
    await run(() => importArenaIntoCollection(detail.id, files, hasCards ? mode : 'replace'), 'arena-empty', 'arena-read');
  }

  async function onSample() {
    const response = await fetch('/sample/collection-sample.csv');
    await importText(await response.text());
  }

  return (
    <Sheet open={open} onClose={onClose} title={t('import.title', detail?.name ?? '')}>
      {result ? (
        <>
          <MatchReportView report={result.report} parsed={result.parsed} />
          <div className="sheet-actions">
            <button type="button" className="btn btn-text" onClick={() => setResult(null)}>
              {t('import.more')}
            </button>
            <button type="button" className="btn btn-filled" onClick={onClose}>
              {t('import.done')}
            </button>
          </div>
        </>
      ) : (
        <>
          <p className="muted small mb-3">{t('import.formats')}</p>

          {hasCards && (
            <fieldset className="field mode-choice">
              <legend>{t('import.mode')}</legend>
              <label className={`mode-option${mode === 'merge' ? ' selected' : ''}`}>
                <input type="radio" name="import-mode" checked={mode === 'merge'} onChange={() => setMode('merge')} />
                <span>
                  <span className="kind-name">{t('collection.import.mode.merge')}</span>
                  <span className="muted small">{t('import.mode.merge.hint')}</span>
                </span>
              </label>
              <label className={`mode-option${mode === 'replace' ? ' selected' : ''}`}>
                <input type="radio" name="import-mode" checked={mode === 'replace'} onChange={() => setMode('replace')} />
                <span>
                  <span className="kind-name">{t('collection.import.mode.replace')}</span>
                  <span className="muted small">{t('import.mode.replace.hint', t('count.cards', detail?.cardCount ?? 0))}</span>
                </span>
              </label>
            </fieldset>
          )}

          <div className="wrap gap-2">
            <label className={`btn btn-filled${busy ? ' disabled' : ''}`}>
              <Icon name="upload" size={18} />
              {t('collection.upload')}
              <input type="file" accept=".csv,.txt,.tsv,.json" hidden onChange={(e) => void onFile(e)} disabled={busy} />
            </label>
            <label className={`btn btn-outlined${busy ? ' disabled' : ''}`}>
              <Icon name="gamepad" size={18} />
              {t('collection.arena.upload')}
              <input type="file" accept=".log,.txt,.json" multiple hidden onChange={(e) => void onArenaFiles(e)} disabled={busy} />
            </label>
          </div>

          <textarea className="textarea mt-3" rows={6} placeholder={t('import.paste')} value={pasted} onChange={(e) => setPasted(e.target.value)} disabled={busy} />
          <div className="row gap-2 mt-2">
            <button type="button" className="link-btn small" onClick={() => void onSample()} disabled={busy}>
              {t('collection.sample')}
            </button>
            <div className="spacer" />
            <button type="button" className="btn btn-filled" onClick={() => void importText(pasted)} disabled={busy || pasted.trim().length === 0}>
              {t('collection.import')}
            </button>
          </div>

          {busy && (
            <>
              <Progress className="mt-3 mb-1" />
              <p className="muted small">{t('collection.importing')}</p>
            </>
          )}
          {error && (
            <Alert severity="warning" className="mt-3">
              {t('collection.error.' + error)}
            </Alert>
          )}
          <p className="muted small mt-3">
            {t('collection.arena.path')} <code>%USERPROFILE%\AppData\LocalLow\Wizards Of The Coast\MTGA\Player.log</code>
          </p>
        </>
      )}
    </Sheet>
  );
}
