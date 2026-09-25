import { useEffect } from 'react';
import { useNavigate } from 'react-router';
import { refreshAnalysisIfStale, setDeckFilter, setScope } from '../actions';
import ColorPips from '../components/ColorPips';
import DeckSummaryCard from '../components/DeckSummaryCard';
import FormatSelect from '../components/FormatSelect';
import { Alert, Paper, Progress } from '../components/Ui';
import { archetypesOf, deckColors, groupDecks, isDeckFiltered, matchesDeckFilter, noDeckFilter, type DeckColor } from '../decks';
import { useT } from '../i18n';
import { hasCollection, scopeIds, useAppState } from '../store';
import type { RankedUnitDto } from '../types';

function ScopeBar() {
  const s = useAppState();
  const t = useT();
  if (!s.user || !s.collections || s.collections.length === 0) return null;
  const selected = new Set(scopeIds(s));
  const all = s.scope === 'all';
  const owned = s.collections.filter((c) => c.kind !== 'wishlist').map((c) => c.id);
  function toggle(id: string) {
    // While "all" is on, every chip looks unselected: a tap picks just that collection.
    if (all) {
      void setScope([id]);
      return;
    }
    const next = selected.has(id) ? [...selected].filter((x) => x !== id) : [...selected, id];
    const everyOwned = next.length === owned.length && owned.every((x) => next.includes(x));
    void setScope(everyOwned || next.length === 0 ? 'all' : next);
  }
  return (
    <div className="scope mb-3">
      <span className="muted small">{t('decks.scope')}:</span>
      <button type="button" className={`chip ${all ? 'chip-primary' : 'chip-default chip-outlined'} chip-click`} onClick={() => void setScope('all')}>
        {t('decks.scope.all')}
      </button>
      {s.collections.map((c) => (
        <button
          key={c.id}
          type="button"
          className={`chip ${!all && selected.has(c.id) ? 'chip-primary' : 'chip-default chip-outlined'} chip-click`}
          onClick={() => toggle(c.id)}
        >
          {c.name}
        </button>
      ))}
      {s.source?.kind === 'text' && (
        <span className="row gap-2">
          <span className="muted small">{t('decks.scope.quick')}</span>
          <button type="button" className="btn btn-text btn-small" onClick={() => void setScope(s.scope)}>
            {t('decks.scope.use')}
          </button>
        </span>
      )}
    </div>
  );
}

function DeckFilterBar({ ranked }: { ranked: readonly RankedUnitDto[] }) {
  const { deckFilter: filter } = useAppState();
  const t = useT();
  function toggleColor(color: DeckColor) {
    const colors = filter.colors.includes(color) ? filter.colors.filter((c) => c !== color) : [...filter.colors, color];
    setDeckFilter({ ...filter, colors });
  }
  return (
    <div className="toolbar-row mb-2">
      <div className="color-filters" role="group" aria-label={t('decks.filter.colors')}>
        {deckColors.map((c) => (
          <button
            key={c}
            type="button"
            className={`color-toggle ct-${c.toLowerCase()}`}
            aria-pressed={filter.colors.includes(c)}
            title={t('color.' + c)}
            aria-label={t('color.' + c)}
            onClick={() => toggleColor(c)}
          />
        ))}
      </div>
      <FormatSelect className="select auto compact" label={t('decks.filter.format')} />
      <select
        className="select auto compact"
        value={filter.archetype ?? ''}
        onChange={(e) => setDeckFilter({ ...filter, archetype: e.target.value || null })}
        aria-label={t('decks.filter.archetype')}
      >
        <option value="">{t('decks.filter.allarchetypes')}</option>
        {archetypesOf(ranked).map((a) => (
          <option key={a.id} value={a.id}>
            {a.name}
          </option>
        ))}
      </select>
    </div>
  );
}

export default function DecksPage() {
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  const hasCollections = s.user !== null && (s.collections?.length ?? 0) > 0;

  useEffect(() => {
    void refreshAnalysisIfStale();
  }, []);

  if (!hasCollection(s) || !s.analysis) {
    return (
      <>
        <h1 className="title">{t('decks.title')}</h1>
        <ScopeBar />
        {s.analyzing ? (
          <>
            <Progress className="mb-1" />
            <p className="muted small">{t('decks.analyzing')}</p>
          </>
        ) : hasCollections ? (
          <Alert severity="info">{t('decks.scope.empty')}</Alert>
        ) : (
          <Paper flat>
            <p className="mb-2">{t('decks.empty')}</p>
            <button type="button" className="btn btn-filled" onClick={() => navigate('/')}>
              {t('nav.collection')}
            </button>
          </Paper>
        )}
      </>
    );
  }

  // One card per archetype: the best color variant that passes the filter, the other buildable ones that pass it as chips.
  const ranked = s.analysis.ranked;
  const filter = s.deckFilter;
  const filtered = isDeckFiltered(filter);
  const unfiltered = groupDecks(ranked);
  const { groups, misses } = filtered ? groupDecks(ranked.filter((r) => matchesDeckFilter(r, filter))) : unfiltered;
  const clearFilter = () => setDeckFilter(noDeckFilter);

  return (
    <>
      <h1 className="title">{t('decks.title')}</h1>
      <ScopeBar />
      <DeckFilterBar ranked={ranked} />
      {filtered && (
        <p className="muted small filter-note">
          {t('decks.filter.showing', groups.length, unfiltered.groups.length)}{' '}
          <button type="button" className="link-btn" onClick={clearFilter}>
            {t('decks.filter.clear')}
          </button>
        </p>
      )}
      {s.analyzing && <Progress className="mb-3" />}
      {groups.length === 0 &&
        !s.analyzing &&
        (filtered && misses.length === 0 ? (
          <div className="empty compact">
            <p className="muted">{t('decks.filter.none')}</p>
            <button type="button" className="btn btn-outlined" onClick={clearFilter}>
              {t('decks.filter.clear')}
            </button>
          </div>
        ) : (
          <Alert severity="info" className="mb-3">
            {t(filtered ? 'decks.filter.nobuildable' : 'decks.none')}
          </Alert>
        ))}
      {groups.length > 0 && (
        <>
          <div className="overline">
            {t('decks.buildable')} ({groups.length})
          </div>
          {groups.map(({ best, others }) => (
            <div key={best.id}>
              <DeckSummaryCard unit={best} deck={s.analysis?.decks[best.id] ?? s.decks[best.id] ?? null} onOpen={(id) => navigate(`/decks/${id}`)} />
              {others.length > 0 && (
                <div className="variants">
                  <span className="muted small">{t('decks.variants')}:</span>
                  {others.map((v) => (
                    <button key={v.id} type="button" className="chip chip-default chip-outlined chip-click" onClick={() => navigate(`/decks/${v.id}`)}>
                      <ColorPips colors={v.colors} />
                      <span>{Math.round(v.score)}</span>
                    </button>
                  ))}
                </div>
              )}
            </div>
          ))}
        </>
      )}
      {misses.length > 0 && (
        <>
          <div className="overline mt-4">{t('decks.misses')}</div>
          {misses.map((f) => (
            <Paper key={f.id} flat className="miss">
              <div className="row gap-2">
                <span className="subtitle">{f.name}</span>
                <ColorPips colors={f.colors} />
              </div>
              {f.failures.map((failure, i) => (
                <p key={i} className="muted small">
                  {failure}
                </p>
              ))}
            </Paper>
          ))}
        </>
      )}
    </>
  );
}
