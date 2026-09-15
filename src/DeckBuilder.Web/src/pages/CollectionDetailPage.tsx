import { useEffect, useRef, useState, type ChangeEvent } from 'react';
import { useNavigate, useParams } from 'react-router';
import { deleteCollection, importArenaIntoCollection, importIntoCollection, removeCollectionCard, saveCollection, setCollectionCard, setScope, toast } from '../actions';
import { ApiError, getCollection, searchCards } from '../api';
import { Icon } from '../components/Icons';
import MatchReportView from '../components/MatchReportView';
import { Alert, Chip, Paper, Progress } from '../components/Ui';
import { useT } from '../i18n';
import { useAppState } from '../store';
import { collectionKinds, type CollectionDetail, type ImportMode, type ImportResult } from '../types';

export default function CollectionDetailPage() {
  const { id = '' } = useParams();
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();

  const [detail, setDetail] = useState<CollectionDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [mode, setMode] = useState<ImportMode>('replace');
  const [pasted, setPasted] = useState('');
  const [result, setResult] = useState<ImportResult | null>(null);
  const [importError, setImportError] = useState<string | null>(null);
  const [editing, setEditing] = useState(false);
  const [editName, setEditName] = useState('');
  const [editKind, setEditKind] = useState('binder');
  const [addName, setAddName] = useState('');
  const [addQty, setAddQty] = useState(1);
  const [addError, setAddError] = useState<string | null>(null);
  const [suggestions, setSuggestions] = useState<string[]>([]);
  const searchTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    setResult(null);
    setImportError(null);
    void getCollection(id)
      .then((d) => {
        if (!cancelled) setDetail(d);
      })
      .catch(() => {
        if (!cancelled) setDetail(null);
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [id]);

  if (!s.user) {
    return <Alert severity="info">{t('collections.signin')}</Alert>;
  }

  const back = (
    <button type="button" className="btn btn-text mb-2" onClick={() => navigate('/')}>
      <Icon name="back" size={18} />
      {t('collection.back')}
    </button>
  );

  if (loading) {
    return (
      <>
        {back}
        <Progress />
      </>
    );
  }
  if (!detail) {
    return (
      <>
        {back}
        <Alert severity="info">{t('collection.notfound')}</Alert>
      </>
    );
  }

  async function runImport(text: string, provider: string | null) {
    setBusy(true);
    setImportError(null);
    setResult(null);
    try {
      const r = await importIntoCollection(id, text, provider, mode);
      setDetail(r.collection);
      setResult(r);
      setPasted('');
      toast(t('collection.imported', r.report.matchedCards, r.report.matchedCopies), 'success');
    } catch (e) {
      setImportError(e instanceof ApiError && e.status === 422 ? e.message : 'api');
    } finally {
      setBusy(false);
    }
  }

  async function onFile(e: ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (file) await runImport(await file.text(), null);
  }

  async function onArenaFiles(e: ChangeEvent<HTMLInputElement>) {
    const files = Array.from(e.target.files ?? []);
    e.target.value = '';
    if (files.length === 0) return;
    setBusy(true);
    setImportError(null);
    setResult(null);
    try {
      const r = await importArenaIntoCollection(id, files, mode);
      if (!r) {
        setImportError('arena-empty');
        return;
      }
      setDetail(r.collection);
      setResult(r);
      toast(t('collection.imported', r.report.matchedCards, r.report.matchedCopies), 'success');
    } catch (e) {
      setImportError(e instanceof ApiError && e.status === 422 ? e.message : 'arena-read');
    } finally {
      setBusy(false);
    }
  }

  async function onSample() {
    const response = await fetch('/sample/collection-sample.csv');
    await runImport(await response.text(), null);
  }

  function onAddNameChange(value: string) {
    setAddName(value);
    setAddError(null);
    if (searchTimer.current) clearTimeout(searchTimer.current);
    if (value.trim().length < 2) {
      setSuggestions([]);
      return;
    }
    searchTimer.current = setTimeout(() => void searchCards(value.trim()).then(setSuggestions), 150);
  }

  async function setCard(name: string, quantity: number) {
    setBusy(true);
    setAddError(null);
    try {
      await setCollectionCard(id, name, quantity);
      const fresh = await getCollection(id);
      if (fresh) setDetail(fresh);
      return true;
    } catch (e) {
      setAddError(e instanceof ApiError && e.status === 422 ? 'unknown' : 'api');
      return false;
    } finally {
      setBusy(false);
    }
  }

  async function addCard() {
    const name = addName.trim();
    if (!name) return;
    if (await setCard(name, Math.max(1, addQty))) {
      setAddName('');
      setAddQty(1);
      setSuggestions([]);
    }
  }

  async function remove(cardId: number) {
    setBusy(true);
    try {
      await removeCollectionCard(id, cardId);
      const fresh = await getCollection(id);
      if (fresh) setDetail(fresh);
    } finally {
      setBusy(false);
    }
  }

  async function saveEdit() {
    const name = editName.trim();
    if (!name) return;
    setBusy(true);
    try {
      setDetail(await saveCollection(id, name, editKind));
      setEditing(false);
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  async function remove_collection() {
    if (!window.confirm(t('collection.delete.confirm'))) return;
    setBusy(true);
    try {
      await deleteCollection(id);
      navigate('/');
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
      setBusy(false);
    }
  }

  async function showDecks() {
    await setScope([id]);
    navigate('/decks');
  }

  return (
    <>
      {back}
      {editing ? (
        <Paper>
          <form
            className="field-row"
            onSubmit={(e) => {
              e.preventDefault();
              void saveEdit();
            }}
          >
            <input className="input grow" value={editName} maxLength={100} onChange={(e) => setEditName(e.target.value)} />
            <select className="select auto" value={editKind} onChange={(e) => setEditKind(e.target.value)}>
              {collectionKinds.map((k) => (
                <option key={k} value={k}>
                  {t('kind.' + k)}
                </option>
              ))}
            </select>
            <button type="submit" className="btn btn-filled" disabled={busy || editName.trim().length === 0}>
              {t('collection.save')}
            </button>
            <button type="button" className="btn btn-text" onClick={() => setEditing(false)}>
              {t('collection.cancel')}
            </button>
          </form>
        </Paper>
      ) : (
        <>
          <div className="row gap-2 mb-1">
            <h1 className="title m-0">{detail.name}</h1>
            <Chip outlined>{t('kind.' + detail.kind)}</Chip>
          </div>
          <p className="muted small mb-2">
            {detail.cardCount} {t('collection.cards')} · {detail.copyCount} {t('collection.copies')}
          </p>
          <div className="wrap gap-2 mb-3">
            <button type="button" className="btn btn-filled" onClick={() => void showDecks()} disabled={detail.cardCount === 0}>
              <Icon name="decks" size={18} />
              {t('collection.decks')}
            </button>
            <button
              type="button"
              className="btn btn-outlined"
              onClick={() => {
                setEditName(detail.name);
                setEditKind(detail.kind);
                setEditing(true);
              }}
            >
              {t('collection.rename')}
            </button>
            <button type="button" className="btn btn-text btn-error" onClick={() => void remove_collection()} disabled={busy}>
              <Icon name="trash" size={18} />
              {t('collection.delete')}
            </button>
          </div>
        </>
      )}

      <Paper>
        <h2 className="subtitle mb-2">{t('collection.import.title')}</h2>
        <div className="radio-row mb-2">
          <label className="radio">
            <input type="radio" name="mode" checked={mode === 'replace'} onChange={() => setMode('replace')} />
            {t('collection.import.mode.replace')}
          </label>
          <label className="radio">
            <input type="radio" name="mode" checked={mode === 'merge'} onChange={() => setMode('merge')} />
            {t('collection.import.mode.merge')}
          </label>
        </div>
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
          <button type="button" className="btn btn-text btn-secondary" onClick={() => void onSample()} disabled={busy}>
            <Icon name="sparkle" size={18} />
            {t('collection.sample')}
          </button>
        </div>
        <textarea className="textarea mt-3" rows={5} placeholder={t('collection.paste')} value={pasted} onChange={(e) => setPasted(e.target.value)} />
        <div className="right mt-2">
          <button type="button" className="btn btn-filled" onClick={() => void runImport(pasted, null)} disabled={busy || pasted.trim().length === 0}>
            {t('collection.import')}
          </button>
        </div>
        {busy && <Progress className="mt-2" />}
        {importError && (
          <Alert severity="warning" className="mt-2">
            {t('collection.error.' + importError)}
          </Alert>
        )}
        {result && (
          <div className="mt-3">
            <MatchReportView report={result.report} parsed={result.parsed} />
          </div>
        )}
      </Paper>

      <Paper className="paper-tight">
        <h2 className="subtitle px-2 pt-1 mb-2">
          {t('collection.cards.title')} ({detail.cardCount})
        </h2>
        <form
          className="field-row px-2 mb-2"
          onSubmit={(e) => {
            e.preventDefault();
            void addCard();
          }}
        >
          <input className="input grow" list="card-names" placeholder={t('collection.add.name')} value={addName} onChange={(e) => onAddNameChange(e.target.value)} autoComplete="off" />
          <datalist id="card-names">
            {suggestions.map((n) => (
              <option key={n} value={n} />
            ))}
          </datalist>
          <input className="input qty-input" type="number" min={1} max={999} value={addQty} onChange={(e) => setAddQty(Number(e.target.value) || 1)} aria-label={t('collection.copies')} />
          <button type="submit" className="btn btn-outlined" disabled={busy || addName.trim().length === 0}>
            {t('collection.add')}
          </button>
        </form>
        {addError && (
          <Alert severity="warning" className="mx-2 mb-2">
            {addError === 'unknown' ? t('collection.add.unknown') : t('collection.error.api')}
          </Alert>
        )}
        {detail.cards.length === 0 ? (
          <p className="muted small px-2 py-2">{t('collection.cards.empty')}</p>
        ) : (
          detail.cards.map((card) => (
            <div key={card.id} className="card-row static">
              {card.image ? <img className="card-thumb" src={card.image} alt="" loading="lazy" decoding="async" crossOrigin="anonymous" /> : <span className="card-thumb placeholder" />}
              <span className="card-main">
                <span className="card-name">{card.name}</span>
              </span>
              <span className="qty">
                <button type="button" className="btn btn-icon" aria-label="-" onClick={() => void setCard(card.name, card.quantity - 1)} disabled={busy}>
                  −
                </button>
                <span className="qty-value">{card.quantity}</span>
                <button type="button" className="btn btn-icon" aria-label="+" onClick={() => void setCard(card.name, card.quantity + 1)} disabled={busy}>
                  +
                </button>
              </span>
              <button type="button" className="btn btn-icon" aria-label={t('collection.remove')} title={t('collection.remove')} onClick={() => void remove(card.id)} disabled={busy}>
                <Icon name="close" size={18} />
              </button>
            </div>
          ))
        )}
      </Paper>
    </>
  );
}
