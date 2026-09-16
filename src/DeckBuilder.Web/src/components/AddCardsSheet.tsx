import { useEffect, useRef, useState } from 'react';
import { toast } from '../actions';
import { searchCards } from '../api';
import { useT } from '../i18n';
import type { CardHit } from '../types';
import type { CollectionEditor } from '../useCollectionEditor';
import { Icon } from './Icons';
import ManaCost from './ManaCost';
import Sheet from './Sheet';

/** Search the card database by name and add copies one tap at a time; the sheet stays open for the next card. */
export default function AddCardsSheet({ open, editor, onClose, onImport }: { open: boolean; editor: CollectionEditor; onClose: () => void; onImport: () => void }) {
  const t = useT();
  const [query, setQuery] = useState('');
  const [hits, setHits] = useState<CardHit[]>([]);
  const [searching, setSearching] = useState(false);
  const [adding, setAdding] = useState<string | null>(null);
  const request = useRef(0);

  useEffect(() => {
    if (!open) {
      setQuery('');
      setHits([]);
    }
  }, [open]);

  useEffect(() => {
    const trimmed = query.trim();
    const current = ++request.current;
    if (trimmed.length < 2) {
      setHits([]);
      setSearching(false);
      return;
    }
    setSearching(true);
    const timer = setTimeout(() => {
      void searchCards(trimmed, 12).then((cards) => {
        if (request.current !== current) return;
        setHits(cards);
        setSearching(false);
      });
    }, 150);
    return () => clearTimeout(timer);
  }, [query]);

  const owned = new Map((editor.detail?.cards ?? []).map((c) => [c.name, c]));

  async function add(hit: CardHit) {
    const existing = owned.get(hit.name);
    if (existing) {
      editor.setQuantity(existing, existing.quantity + 1);
      return;
    }
    if (adding) return;
    setAdding(hit.name);
    try {
      await editor.add(hit.name, 1);
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    } finally {
      setAdding(null);
    }
  }

  return (
    <Sheet open={open} onClose={onClose} title={t('add.title', editor.detail?.name ?? '')} className="sheet-tall">
      <form
        className="search-box mb-2"
        onSubmit={(e) => {
          e.preventDefault();
          if (hits[0]) void add(hits[0]);
        }}
      >
        <Icon name="search" size={18} className="muted" />
        <input
          className="search-input"
          type="search"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          placeholder={t('add.placeholder')}
          aria-label={t('add.placeholder')}
          data-autofocus
          autoComplete="off"
          autoCorrect="off"
          spellCheck={false}
        />
      </form>

      {query.trim().length < 2 ? (
        <div className="muted small add-hint">
          <p>{t('add.hint')}</p>
          <p>
            {t('add.bulk')}{' '}
            <button type="button" className="link-btn" onClick={onImport}>
              {t('add.bulk.import')}
            </button>
          </p>
        </div>
      ) : hits.length === 0 ? (
        <p className="muted small add-hint">{searching ? t('add.searching') : t('add.none')}</p>
      ) : (
        <div className="hit-list">
          {hits.map((hit) => {
            const have = owned.get(hit.name);
            return (
              <div key={hit.name} className="card-row static">
                {hit.image ? <img className="card-thumb" src={hit.image} alt="" loading="lazy" decoding="async" crossOrigin="anonymous" /> : <span className="card-thumb placeholder" />}
                <span className="card-main">
                  <span className="card-name">
                    {hit.name} <ManaCost cost={hit.manaCost} />
                  </span>
                  <span className="card-sub">{hit.typeLine}</span>
                  {have && <span className="card-have">{t('add.have', have.quantity)}</span>}
                </span>
                <button type="button" className={`btn ${have ? 'btn-outlined' : 'btn-filled'} btn-small`} onClick={() => void add(hit)} disabled={adding === hit.name} aria-label={t('qty.more', hit.name)}>
                  <Icon name="plus" size={16} />
                  {have ? '1' : t('collection.add')}
                </button>
              </div>
            );
          })}
        </div>
      )}
    </Sheet>
  );
}
