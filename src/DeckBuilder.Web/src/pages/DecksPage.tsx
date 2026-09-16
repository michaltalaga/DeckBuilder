import { useEffect } from 'react';
import { useNavigate } from 'react-router';
import { refreshAnalysisIfStale, setScope } from '../actions';
import ColorPips from '../components/ColorPips';
import DeckSummaryCard from '../components/DeckSummaryCard';
import { Alert, Paper, Progress } from '../components/Ui';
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

  // One card per archetype: the best color variant, the other buildable variants as chips.
  const ranked = s.analysis.ranked;
  const groups: { best: RankedUnitDto; others: RankedUnitDto[] }[] = [];
  const byArchetype = new Map<string, { best: RankedUnitDto; others: RankedUnitDto[] }>();
  for (const r of ranked.filter((x) => x.passesGate)) {
    const group = byArchetype.get(r.archetypeId);
    if (group) group.others.push(r);
    else {
      const g = { best: r, others: [] as RankedUnitDto[] };
      byArchetype.set(r.archetypeId, g);
      groups.push(g);
    }
  }
  const misses: RankedUnitDto[] = [];
  const seen = new Set<string>();
  for (const r of ranked.filter((x) => !x.passesGate)) {
    if (byArchetype.has(r.archetypeId) || seen.has(r.archetypeId)) continue;
    seen.add(r.archetypeId);
    misses.push(r);
  }

  return (
    <>
      <h1 className="title">{t('decks.title')}</h1>
      <ScopeBar />
      {s.analyzing && <Progress className="mb-3" />}
      {groups.length === 0 && !s.analyzing && (
        <Alert severity="info" className="mb-3">
          {t('decks.none')}
        </Alert>
      )}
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
