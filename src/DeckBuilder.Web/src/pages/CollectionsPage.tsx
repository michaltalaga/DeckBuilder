import { useEffect, useRef, useState } from 'react';
import { useNavigate } from 'react-router';
import { createCollection, loadCollections, signIn, toast } from '../actions';
import { findCards } from '../api';
import CollectionFormSheet from '../components/CollectionFormSheet';
import { Icon, kindIcon } from '../components/Icons';
import QuickImport from '../components/QuickImport';
import { cardTap, normalImage } from '../components/CardPreview';
import { Paper, Progress } from '../components/Ui';
import { formatAgo, useT } from '../i18n';
import { useAppState } from '../store';
import type { OwnedCard } from '../types';

export default function CollectionsPage() {
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  const [creating, setCreating] = useState(false);
  const [query, setQuery] = useState('');
  const [found, setFound] = useState<OwnedCard[] | null>(null);
  const request = useRef(0);
  const userId = s.user?.id ?? null;

  // Counts may have changed on another device; the list is one small query.
  useEffect(() => {
    if (userId) void loadCollections();
  }, [userId]);

  useEffect(() => {
    const trimmed = query.trim();
    const current = ++request.current;
    if (trimmed.length < 2) {
      setFound(null);
      return;
    }
    const timer = setTimeout(() => {
      void findCards(trimmed)
        .then((cards) => {
          if (request.current === current) setFound(cards);
        })
        .catch(() => {
          if (request.current === current) setFound([]);
        });
    }, 250);
    return () => clearTimeout(timer);
  }, [query]);

  if (!s.user) {
    if (!s.authAvailable) return <QuickImport />;
    return (
      <>
        <h1 className="title">{t('collections.title')}</h1>
        <div className="empty">
          <span className="empty-icon">
            <Icon name="collection" size={32} />
          </span>
          <h2 className="subtitle">{t('collections.anon.title')}</h2>
          <p className="muted">{t('collections.anon.text')}</p>
          <button type="button" className="btn btn-filled mt-2" onClick={() => void signIn('/')}>
            <span className="google-g">G</span>
            {t('account.signin.google')}
          </button>
        </div>
        <h2 className="subtitle mt-4 mb-1">{t('collections.anon.quick')}</h2>
        <p className="muted small mb-3">{t('collection.intro')}</p>
        <QuickImport intro={false} />
      </>
    );
  }

  async function create(name: string, kind: string) {
    try {
      const created = await createCollection(name, kind);
      setCreating(false);
      navigate(`/collections/${created.id}`);
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    }
  }

  const collections = s.collections;
  const copies = (collections ?? []).reduce((n, c) => n + c.copyCount, 0);
  const searching = query.trim().length >= 2;

  return (
    <>
      <div className="page-head">
        <div className="page-head-main">
          <h1 className="title m-0">{t('collections.title')}</h1>
          {collections && collections.length > 0 && (
            <p className="muted small m-0">
              {t('count.collections', collections.length)} · {t('count.copies', copies)}
            </p>
          )}
        </div>
        {collections && collections.length > 0 && (
          <button type="button" className="btn btn-filled" onClick={() => setCreating(true)}>
            <Icon name="plus" size={18} />
            {t('collections.new.short')}
          </button>
        )}
      </div>

      {collections === null ? (
        <Progress className="mt-3" />
      ) : collections.length === 0 ? (
        <div className="empty">
          <span className="empty-icon">
            <Icon name="collection" size={32} />
          </span>
          <h2 className="subtitle">{t('collections.empty.title')}</h2>
          <p className="muted">{t('collections.empty.text')}</p>
          <button type="button" className="btn btn-filled mt-2" onClick={() => setCreating(true)}>
            <Icon name="plus" size={18} />
            {t('collections.empty.create')}
          </button>
        </div>
      ) : (
        <>
          <label className="search-box mb-3">
            <Icon name="search" size={18} className="muted" />
            <input
              className="search-input"
              type="search"
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              placeholder={t('collections.find.placeholder')}
              aria-label={t('collections.find.placeholder')}
              autoComplete="off"
              spellCheck={false}
            />
          </label>

          {searching ? (
            found === null ? (
              <Progress />
            ) : found.length === 0 ? (
              <p className="muted small px-2">{t('collections.find.none')}</p>
            ) : (
              <Paper className="paper-tight">
                {found.map((card) => (
                  <div key={card.name} className="card-row static" {...cardTap(card.name, normalImage(card.image))}>
                    {card.image ? <img className="card-thumb" src={card.image} alt="" loading="lazy" decoding="async" crossOrigin="anonymous" /> : <span className="card-thumb placeholder" />}
                    <span className="card-main">
                      <span className="card-name">
                        {card.name} <span className="muted small">×{card.quantity}</span>
                      </span>
                      <span className="places">
                        {card.places.map((place) => (
                          <button
                            key={place.collectionId}
                            type="button"
                            className="chip chip-default chip-outlined chip-click"
                            onClick={() => navigate(`/collections/${place.collectionId}?q=${encodeURIComponent(card.name)}`)}
                          >
                            <Icon name={kindIcon(place.kind)} size={14} />
                            {place.collectionName} ×{place.quantity}
                          </button>
                        ))}
                      </span>
                    </span>
                  </div>
                ))}
              </Paper>
            )
          ) : (
            <Paper className="paper-tight">
              {collections.map((c) => (
                <button key={c.id} type="button" className="list-row" onClick={() => navigate(`/collections/${c.id}`)}>
                  <span className="kind-avatar" aria-hidden="true">
                    <Icon name={kindIcon(c.kind)} size={20} />
                  </span>
                  <span className="list-main">
                    <span className="list-title">{c.name}</span>
                    <span className="muted small">
                      {t('kind.' + c.kind)} · {t('count.cards', c.cardCount)} · {t('count.copies', c.copyCount)} · {formatAgo(s.lang, c.updatedAt)}
                    </span>
                  </span>
                  <Icon name="chevron" className="muted" />
                </button>
              ))}
            </Paper>
          )}
        </>
      )}

      {collections !== null && (
        <details className="details mt-4">
          <summary>{t('collections.quick')}</summary>
          <p className="muted small mt-1 mb-3">{t('collections.quick.text')}</p>
          <QuickImport intro={false} />
        </details>
      )}

      <CollectionFormSheet open={creating} title={t('collections.new')} submitLabel={t('collections.create')} onSubmit={create} onClose={() => setCreating(false)} />
    </>
  );
}
