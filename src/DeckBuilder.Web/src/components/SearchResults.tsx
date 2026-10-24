import { useT } from '../i18n';
import { isBasicLand } from '../owned';
import { usePref } from '../prefs';
import type { CardHit } from '../types';
import { cardTap, normalImage } from './CardPreview';
import { Icon } from './Icons';
import ManaCost from './ManaCost';
import { Progress } from './Ui';

const views = ['list', 'grid'] as const;

/**
 * Search hits as rows or as card images, a page at a time. Tapping a card shows it; only the add button adds it,
 * and the results stay where they are so several cards can be added from one search.
 */
export default function SearchResults({
  hits,
  total,
  busy,
  onAdd,
  addLabel,
  have,
  owned,
  onMore,
}: {
  hits: CardHit[];
  total: number;
  busy: boolean;
  onAdd: (hit: CardHit) => void;
  /** The word on the add button, e.g. "add". */
  addLabel: string;
  /** Copies of the card the player already has here, shown next to it. */
  have?: (hit: CardHit) => number | undefined;
  /** Copies of the card the player owns, when known for every card; otherwise the ones a search of their own cards gives. */
  owned?: (hit: CardHit) => number;
  /** Loads the next page of hits. */
  onMore: () => void;
}) {
  const t = useT();
  const [view, setView] = usePref('search.view', views, 'list');
  /** Copies owned, null when not known; basic lands have none to own. */
  const ownedOf = (hit: CardHit): number | null => (isBasicLand(hit.typeLine) ? null : (owned?.(hit) ?? hit.owned ?? null));

  return (
    <div className="results">
      <div className="results-head">
        <span className="muted small">{t('search.results', total)}</span>
        <div className="spacer" />
        <div className="segmented" role="group" aria-label={t('collection.view')}>
          <button type="button" aria-pressed={view === 'list'} title={t('collection.view.list')} aria-label={t('collection.view.list')} onClick={() => setView('list')}>
            <Icon name="list" size={18} />
          </button>
          <button type="button" aria-pressed={view === 'grid'} title={t('collection.view.grid')} aria-label={t('collection.view.grid')} onClick={() => setView('grid')}>
            <Icon name="grid" size={18} />
          </button>
        </div>
      </div>

      {view === 'list' ? (
        <div className="hit-list">
          {hits.map((hit) => {
            const copies = have?.(hit);
            const own = ownedOf(hit);
            return (
              <div key={hit.name} className="card-row static" {...cardTap(hit.name, normalImage(hit.image))}>
                {hit.image ? <img className="card-thumb" src={hit.image} alt="" loading="lazy" decoding="async" crossOrigin="anonymous" /> : <span className="card-thumb placeholder" />}
                <span className="card-main">
                  <span className="card-name">
                    {hit.name} <ManaCost cost={hit.manaCost} />
                  </span>
                  <span className="card-sub">{hit.typeLine}</span>
                  {own !== null && (own > 0 ? <span className="card-have">{t('search.owned.copies', own)}</span> : <span className="card-sub">{t('owned.none')}</span>)}
                </span>
                {copies ? <span className="card-copies">×{copies}</span> : null}
                <button type="button" className="btn btn-filled btn-small" onClick={() => onAdd(hit)} aria-label={t('qty.more', hit.name)}>
                  <Icon name="plus" size={16} />
                  {addLabel}
                </button>
              </div>
            );
          })}
        </div>
      ) : (
        <div className="card-grid">
          {hits.map((hit) => {
            const copies = have?.(hit);
            const own = ownedOf(hit);
            const art = normalImage(hit.image);
            return (
              <div key={hit.name} className="hit-tile" {...cardTap(hit.name, art)}>
                {hit.image ? (
                  <img className="hit-tile-art" data-card-art="" src={hit.image} srcSet={art ? `${hit.image} 146w, ${art} 488w` : undefined} sizes="(min-width: 960px) 150px, 31vw" alt={hit.name} loading="lazy" decoding="async" crossOrigin="anonymous" />
                ) : (
                  <span className="hit-tile-art grid-placeholder" data-card-art="">
                    {hit.name}
                  </span>
                )}
                {copies ? <span className="qty-badge">×{copies}</span> : null}
                {own ? <span className="owned-badge">{t('search.owned.copies', own)}</span> : null}
                <button type="button" className="hit-tile-add" onClick={() => onAdd(hit)} aria-label={t('qty.more', hit.name)}>
                  <Icon name="plus" size={16} />
                  {addLabel}
                </button>
              </div>
            );
          })}
        </div>
      )}

      {busy && <Progress className="mt-2" />}
      {hits.length < total && (
        <div className="results-more">
          <span className="muted small">{t('search.showing', hits.length, total)}</span>
          <button type="button" className="btn btn-outlined btn-small" onClick={onMore} disabled={busy}>
            {t('search.more')}
          </button>
        </div>
      )}
    </div>
  );
}
