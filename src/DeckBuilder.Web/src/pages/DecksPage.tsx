import { useNavigate } from 'react-router';
import ColorPips from '../components/ColorPips';
import DeckSummaryCard from '../components/DeckSummaryCard';
import { Alert, Paper, Progress } from '../components/Ui';
import { useT } from '../i18n';
import { hasCollection, useAppState } from '../store';
import type { RankedUnitDto } from '../types';

export default function DecksPage() {
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();

  if (!hasCollection(s) || !s.analysis) {
    return (
      <>
        <h1 className="title">{t('decks.title')}</h1>
        {s.analyzing ? (
          <>
            <Progress className="mb-1" />
            <p className="muted small">{t('decks.analyzing')}</p>
          </>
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
