import { useEffect, useState } from 'react';
import { toast } from '../actions';
import { useT } from '../i18n';
import type { CardHit } from '../types';
import { useCardSearch } from '../useCardSearch';
import type { CollectionEditor } from '../useCollectionEditor';
import { Icon } from './Icons';
import SearchResults from './SearchResults';
import Sheet from './Sheet';

/** Search the card database and add copies one tap at a time; the sheet and its results stay put for the next card. */
export default function AddCardsSheet({ open, editor, onClose, onImport }: { open: boolean; editor: CollectionEditor; onClose: () => void; onImport: () => void }) {
  const t = useT();
  const [query, setQuery] = useState('');
  const [adding, setAdding] = useState<string | null>(null);
  const search = useCardSearch(query);

  useEffect(() => {
    if (!open) setQuery('');
  }, [open]);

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
      <div className="search-box mb-2">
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
      </div>

      {!search.active ? (
        <div className="muted small add-hint">
          <p>{t('add.hint')}</p>
          <p>
            {t('add.bulk')}{' '}
            <button type="button" className="link-btn" onClick={onImport}>
              {t('add.bulk.import')}
            </button>
          </p>
        </div>
      ) : search.total === 0 ? (
        <p className="muted small add-hint">{search.busy ? t('add.searching') : t('add.none')}</p>
      ) : (
        <SearchResults
          hits={search.hits}
          total={search.total}
          busy={search.busy}
          onAdd={(hit) => void add(hit)}
          addLabel={t('collection.add')}
          have={(hit) => owned.get(hit.name)?.quantity}
          onMore={search.more}
        />
      )}
    </Sheet>
  );
}
