import { useState } from 'react';
import { useNavigate } from 'react-router';
import { createCollection, signIn, toast } from '../actions';
import { Icon } from '../components/Icons';
import QuickImport from '../components/QuickImport';
import { Chip, Paper } from '../components/Ui';
import { useT } from '../i18n';
import { useAppState } from '../store';
import { collectionKinds } from '../types';

export default function CollectionsPage() {
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  const [name, setName] = useState('');
  const [kind, setKind] = useState('binder');
  const [creating, setCreating] = useState(false);

  if (!s.user) {
    return (
      <>
        {s.authAvailable && (
          <Paper flat>
            <p className="mb-2">{t('collections.signin')}</p>
            <button type="button" className="btn btn-filled" onClick={() => void signIn('/')}>
              <span className="google-g">G</span>
              {t('account.signin.google')}
            </button>
          </Paper>
        )}
        <QuickImport />
      </>
    );
  }

  async function create() {
    const trimmed = name.trim();
    if (!trimmed) return;
    setCreating(true);
    try {
      const created = await createCollection(trimmed, kind);
      setName('');
      navigate(`/collections/${created.id}`);
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    } finally {
      setCreating(false);
    }
  }

  const collections = s.collections ?? [];
  return (
    <>
      <h1 className="title">{t('collections.title')}</h1>
      <p className="muted mb-3">{t('collections.intro')}</p>

      <Paper>
        <h2 className="subtitle mb-2">{t('collections.new')}</h2>
        <form
          className="field-row"
          onSubmit={(e) => {
            e.preventDefault();
            void create();
          }}
        >
          <input className="input grow" placeholder={t('collections.name')} value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />
          <select className="select auto" value={kind} onChange={(e) => setKind(e.target.value)} aria-label={t('collections.kind')}>
            {collectionKinds.map((k) => (
              <option key={k} value={k}>
                {t('kind.' + k)}
              </option>
            ))}
          </select>
          <button type="submit" className="btn btn-filled" disabled={creating || name.trim().length === 0}>
            {t('collections.create')}
          </button>
        </form>
      </Paper>

      {collections.length === 0 ? (
        <Paper flat>
          <p className="muted">{t('collections.empty')}</p>
        </Paper>
      ) : (
        <Paper className="paper-tight">
          {collections.map((c) => (
            <button key={c.id} type="button" className="list-row" onClick={() => navigate(`/collections/${c.id}`)}>
              <span className="list-main">
                <span className="row gap-2">
                  <span className="list-title">{c.name}</span>
                  <Chip outlined>{t('kind.' + c.kind)}</Chip>
                </span>
                <span className="muted small">
                  {c.cardCount} {t('collection.cards')} · {c.copyCount} {t('collection.copies')} · {t('collections.updated')}{' '}
                  {new Date(c.updatedAt).toLocaleDateString()}
                </span>
              </span>
              <Icon name="chevron" className="muted" />
            </button>
          ))}
        </Paper>
      )}

      <details className="details mt-3">
        <summary>{t('collections.quick')}</summary>
        <div className="mt-2">
          <QuickImport intro={false} />
        </div>
      </details>
    </>
  );
}
