import { useState, type ChangeEvent } from 'react';
import { useNavigate } from 'react-router';
import { clearCollection, importArenaFiles, importText, toast } from '../actions';
import { useT } from '../i18n';
import { getState, hasCollection, useAppState } from '../store';
import { Icon } from './Icons';
import MatchReportView from './MatchReportView';
import { Alert, Paper, Progress } from './Ui';

/** Paste or upload a list and get decks without saving anything to an account. */
export default function QuickImport({ intro = true }: { intro?: boolean }) {
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  const [pasted, setPasted] = useState('');

  function announce() {
    const state = getState();
    if (!hasCollection(state) || !state.analysis) return;
    toast(`${t('collection.matched')}: ${state.analysis.report.matchedCards} ${t('collection.cards')}`, 'success');
    navigate('/decks');
  }

  async function importAndGo(text: string) {
    await importText(text);
    announce();
  }

  async function onFile(e: ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file) return;
    await importAndGo(await file.text());
  }

  async function onArenaFiles(e: ChangeEvent<HTMLInputElement>) {
    const files = Array.from(e.target.files ?? []);
    e.target.value = '';
    if (files.length === 0) return;
    await importArenaFiles(files);
    announce();
  }

  async function loadSample() {
    const response = await fetch('/sample/collection-sample.csv');
    setPasted('');
    await importAndGo(await response.text());
  }

  const busy = s.analyzing;
  const quick = s.source?.kind === 'text' && s.analysis && !s.analysis.error;
  return (
    <>
      {intro && (
        <>
          <h1 className="title">{t('collection.title')}</h1>
          <p className="muted mb-3">{t('collection.intro')}</p>
        </>
      )}

      <Paper>
        <div className="wrap gap-2">
          <label className={`btn btn-filled${busy ? ' disabled' : ''}`}>
            <Icon name="upload" size={18} />
            {t('collection.upload')}
            <input type="file" accept=".csv,.txt,.tsv,.json" hidden onChange={(e) => void onFile(e)} disabled={busy} />
          </label>
          <button type="button" className="btn btn-outlined btn-secondary" onClick={() => void loadSample()} disabled={busy}>
            <Icon name="sparkle" size={18} />
            {t('collection.sample')}
          </button>
        </div>
        <textarea className="textarea mt-3" rows={6} placeholder={t('collection.paste')} value={pasted} onChange={(e) => setPasted(e.target.value)} />
        <div className="right mt-2">
          <button type="button" className="btn btn-filled" onClick={() => void importAndGo(pasted)} disabled={busy || pasted.trim().length === 0}>
            {t('collection.import')}
          </button>
        </div>
      </Paper>

      <Paper>
        <h2 className="subtitle">{t('collection.arena.title')}</h2>
        <p className="muted small mb-2">{t('collection.arena.intro')}</p>
        <label className={`btn btn-outlined${busy ? ' disabled' : ''}`}>
          <Icon name="gamepad" size={18} />
          {t('collection.arena.upload')}
          <input type="file" accept=".log,.txt,.json" multiple hidden onChange={(e) => void onArenaFiles(e)} disabled={busy} />
        </label>
        <p className="muted small mt-2">
          {t('collection.arena.path')} <code>%USERPROFILE%\AppData\LocalLow\Wizards Of The Coast\MTGA\Player.log</code>
        </p>
        <p className="muted small">{t('collection.arena.note')}</p>
      </Paper>

      {busy && (
        <>
          <Progress className="mb-1" />
          <p className="muted small mb-3">{t('collection.importing')}</p>
        </>
      )}

      {s.importError && (
        <Alert severity="warning" className="mb-3">
          {t('collection.error.' + s.importError)}
          {s.importErrorDetail && <span className="muted"> ({s.importErrorDetail})</span>}
        </Alert>
      )}

      {quick && s.analysis && (
        <Paper>
          <MatchReportView report={s.analysis.report} parsed={s.analysis.parsed} />
          <p className="muted small mb-3">{t('collection.basics')}</p>
          <div className="wrap gap-2">
            <button type="button" className="btn btn-filled" onClick={() => navigate('/decks')}>
              {t('collection.find')}
              <Icon name="arrow" size={18} />
            </button>
            <button type="button" className="btn btn-text btn-error" onClick={() => void clearCollection()}>
              {t('collection.clear')}
            </button>
          </div>
        </Paper>
      )}
    </>
  );
}
