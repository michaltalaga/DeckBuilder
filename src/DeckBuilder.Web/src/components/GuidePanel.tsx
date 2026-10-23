import { Fragment, useEffect, useMemo, useRef, useState } from 'react';
import * as api from '../api';
import { signIn } from '../actions';
import { deckList, splitCardRefs, waitForJob } from '../deckTools';
import { formatAgo, useT } from '../i18n';
import { useAppState } from '../store';
import type { AiStatus, DeckDto, DeckPlanDto, GuideDto } from '../types';
import { cardPreview } from './CardPreview';
import { Icon } from './Icons';
import ManaCost from './ManaCost';
import { Alert, Chip, Paper, Progress } from './Ui';

type GuideState = { status: AiStatus | 'loading' | 'error'; guide?: GuideDto | null; error?: string | null };

/** Guides already fetched this session, by deck list, language and format: switching tabs shows them at once. */
const guides = new Map<string, GuideDto>();

/** "How to play": Claude's guide to the deck, written on request and kept on the server for everyone with the same list. */
export default function GuidePanel({ deck, plan, onOpenCard, format }: { deck: DeckDto; plan: DeckPlanDto | null; onOpenCard: (name: string) => void; format?: string | null }) {
  const s = useAppState();
  const t = useT();
  const cards = useMemo(() => deckList(deck), [deck]);
  const key = JSON.stringify([s.lang, format ?? s.format, cards, plan]);
  const [state, setGuideState] = useState<GuideState>(() => {
    const known = guides.get(key);
    return known ? { status: 'ready', guide: known } : { status: 'loading' };
  });
  const run = useRef(0);

  async function ask(options: { cachedOnly?: boolean; refresh?: boolean }) {
    const id = ++run.current;
    const current = () => run.current === id;
    try {
      const response = await api.deckGuide({ format: format ?? s.format, lang: s.lang, cards, plan, ...options });
      if (!current()) return;
      if (response.status === 'ready' && response.guide) {
        guides.set(key, response.guide);
        setGuideState({ status: 'ready', guide: response.guide });
        return;
      }
      if (response.status !== 'running' || !response.jobId) {
        setGuideState({ status: response.status, error: response.error });
        return;
      }
      setGuideState({ status: 'running' });
      const job = await waitForJob(response.jobId, () => !current());
      if (!current()) return;
      if (job?.status === 'done' && job.guide) {
        guides.set(key, job.guide);
        setGuideState({ status: 'ready', guide: job.guide });
      } else {
        setGuideState({ status: 'failed', error: job?.error ?? null });
      }
    } catch (e) {
      if (current()) setGuideState({ status: 'error', error: e instanceof Error ? e.message : String(e) });
    }
  }

  useEffect(() => {
    if (!guides.has(key)) void ask({ cachedOnly: true });
    return () => {
      run.current++;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key]);

  const rich = (text: string) =>
    splitCardRefs(text).map((part, i) =>
      typeof part === 'string' ? (
        <Fragment key={i}>{part}</Fragment>
      ) : 'mana' in part ? (
        <ManaCost key={i} cost={part.mana} />
      ) : (
        <button key={i} type="button" className="card-ref" onClick={() => onOpenCard(part.card)} {...cardPreview(part.card)}>
          {part.card}
        </button>
      ),
    );

  if (state.status === 'loading') return <Progress className="mt-2" />;

  if (state.status !== 'ready' || !state.guide) {
    return (
      <Paper>
        <p className="mb-2">{t('guide.intro')}</p>
        {state.status === 'running' ? (
          <>
            <Progress className="mb-1" />
            <p className="muted small">{t('guide.writing')}</p>
          </>
        ) : state.status === 'unavailable' ? (
          <Alert severity="info">{t('ai.unavailable')}</Alert>
        ) : state.status === 'signin' ? (
          <>
            <Alert severity="info" className="mb-2">
              {t('ai.signin')}
            </Alert>
            <button type="button" className="btn btn-outlined" onClick={() => void signIn(window.location.pathname + window.location.search)}>
              {t('account.signin')}
            </button>
          </>
        ) : state.status === 'limit' ? (
          <Alert severity="warning">{t('ai.limit')}</Alert>
        ) : (
          <>
            {(state.status === 'failed' || state.status === 'error') && (
              <Alert severity="error" className="mb-2">
                {t('guide.failed', state.error ?? '')}
              </Alert>
            )}
            <button type="button" className="btn btn-filled" onClick={() => void ask({})}>
              <Icon name="sparkle" size={18} />
              {t('guide.write')}
            </button>
          </>
        )}
      </Paper>
    );
  }

  const g = state.guide;
  return (
    <Paper className="guide">
      <h2 className="subtitle">
        {t('guide.plan')} {g.pace && <Chip outlined>{t('guide.pace.' + g.pace)}</Chip>}
      </h2>
      <p>{rich(g.plan)}</p>

      {g.keyCards.length > 0 && (
        <>
          <h3 className="subtitle mt-3">{t('guide.keyCards')}</h3>
          <ul className="guide-list">
            {g.keyCards.map((k, i) => (
              <li key={i}>
                <button type="button" className="card-ref" onClick={() => onOpenCard(k.card)} {...cardPreview(k.card)}>
                  {k.card}
                </button>{' '}
                — {rich(k.text)}
              </li>
            ))}
          </ul>
        </>
      )}

      {g.synergies.length > 0 && (
        <>
          <h3 className="subtitle mt-3">{t('guide.synergies')}</h3>
          <ul className="guide-list">
            {g.synergies.map((syn, i) => (
              <li key={i}>
                {syn.cards.map((c, j) => (
                  <Fragment key={c}>
                    {j > 0 && ' + '}
                    <button type="button" className="card-ref" onClick={() => onOpenCard(c)} {...cardPreview(c)}>
                      {c}
                    </button>
                  </Fragment>
                ))}
                : {rich(syn.text)}
              </li>
            ))}
          </ul>
        </>
      )}

      {(g.keep.length > 0 || g.mulligan.length > 0) && (
        <>
          <h3 className="subtitle mt-3">{t('guide.mulligan')}</h3>
          {g.keep.length > 0 && (
            <>
              <p className="small muted mt-1">{t('guide.keep')}</p>
              <ul className="guide-list">
                {g.keep.map((x, i) => (
                  <li key={i}>{rich(x)}</li>
                ))}
              </ul>
            </>
          )}
          {g.mulligan.length > 0 && (
            <>
              <p className="small muted mt-1">{t('guide.mull')}</p>
              <ul className="guide-list">
                {g.mulligan.map((x, i) => (
                  <li key={i}>{rich(x)}</li>
                ))}
              </ul>
            </>
          )}
        </>
      )}

      {g.turns.length > 0 && (
        <>
          <h3 className="subtitle mt-3">{t('guide.turns')}</h3>
          <dl className="guide-turns">
            {g.turns.map((turn, i) => (
              <Fragment key={i}>
                <dt>{turn.when}</dt>
                <dd>{rich(turn.text)}</dd>
              </Fragment>
            ))}
          </dl>
        </>
      )}

      {g.tips.length > 0 && (
        <>
          <h3 className="subtitle mt-3">{t('guide.tips')}</h3>
          <ul className="guide-list">
            {g.tips.map((x, i) => (
              <li key={i}>{rich(x)}</li>
            ))}
          </ul>
        </>
      )}

      {g.watchOut.length > 0 && (
        <>
          <h3 className="subtitle mt-3">{t('guide.watchOut')}</h3>
          <ul className="guide-list">
            {g.watchOut.map((x, i) => (
              <li key={i}>{rich(x)}</li>
            ))}
          </ul>
        </>
      )}

      <p className="muted small mt-3">
        {t('guide.written', formatAgo(s.lang, g.createdAt))}{' '}
        <button
          type="button"
          className="link-btn"
          onClick={() => {
            guides.delete(key);
            void ask({ refresh: true });
          }}
        >
          {t('guide.rewrite')}
        </button>
      </p>
    </Paper>
  );
}
