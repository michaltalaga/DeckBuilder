import { useState } from 'react';
import { useT } from '../i18n';
import { usePref } from '../prefs';
import { useAppState } from '../store';
import type { CardHit } from '../types';
import { useCardSearch } from '../useCardSearch';
import { useOwnedCopies } from '../useOwnedCopies';
import { Icon } from './Icons';
import SearchResults from './SearchResults';

const owning = ['on', 'off'] as const;

/**
 * Search cards by name, type or text — every card or only the player's own — and add them one copy at a time. Every hit shows the
 * copies the player owns once their cards are known.
 */
export default function AddCardBox({ onAdd, placeholder, have, format }: { onAdd: (card: CardHit) => void; placeholder: string; have?: (card: CardHit) => number | undefined; format?: string | null }) {
  const s = useAppState();
  const t = useT();
  const ownedCopies = useOwnedCopies();
  const [query, setQuery] = useState('');
  const [mine, setMine] = usePref('search.owned', owning, 'on');

  // Only a signed-in player with collections can search their own cards.
  const canPickMine = !!s.user && (s.collections?.length ?? 0) > 0;
  const owned = canPickMine && mine === 'on';
  const search = useCardSearch(query, owned, format ?? null);

  return (
    <div className="add-card">
      <div className="search-box">
        <Icon name="search" size={18} className="muted" />
        <input
          className="search-input"
          type="search"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          placeholder={placeholder}
          aria-label={placeholder}
          autoComplete="off"
          autoCorrect="off"
          spellCheck={false}
        />
      </div>
      {canPickMine && (
        <div className="wrap gap-2 mt-2">
          <button type="button" className={`chip chip-click ${owned ? 'chip-primary' : 'chip-outlined'}`} aria-pressed={owned} onClick={() => setMine(owned ? 'off' : 'on')}>
            <Icon name="collection" size={14} />
            {t('search.owned')}
          </button>
        </div>
      )}
      {search.active && search.total === 0 && !search.busy && (
        <p className="muted small mt-2">
          {owned ? (
            <>
              {t('search.owned.none')}{' '}
              <button type="button" className="link-btn" onClick={() => setMine('off')}>
                {t('search.owned.all')}
              </button>
            </>
          ) : (
            t('add.none')
          )}
        </p>
      )}
      {search.total > 0 && (
        <SearchResults hits={search.hits} total={search.total} busy={search.busy} onAdd={onAdd} addLabel={t('build.add')} have={have} owned={ownedCopies ? (hit) => ownedCopies.get(hit.name) ?? 0 : undefined} onMore={search.more} />
      )}
    </div>
  );
}
