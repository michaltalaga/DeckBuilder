import { useEffect, useRef, useState } from 'react';
import * as api from '../api';
import { saveCustomDeck, signIn, toast } from '../actions';
import { applyChange, commented, planAfter, suggestRound } from '../decks';
import { deckSource, isArenaFormat, waitForJob } from '../deckTools';
import { useT } from '../i18n';
import { readPref, writePref } from '../prefs';
import { useAppState } from '../store';
import type { AiStatus, ChangesDto, CustomDeckDto, DeckCardDto, DeckDto, EntryDto, SuggestRoundDto } from '../types';
import BudgetPicker, { readBudget, writeBudget } from './BudgetPicker';
import { CardName } from './CardPreview';
import ChangeLine, { landsOf } from './ChangeLine';
import { Icon } from './Icons';
import QuantityStepper from './QuantityStepper';
import { Alert, Chip, Paper, Progress } from './Ui';

/** How many cards to ask for while the deck has free slots; 60 means as many as fit. */
const suggestSteps = ['5', '10', '20', '60'] as const;

const changeSteps = ['4', '8', '12', '16', '20'] as const;

/**
 * Suggest and Improve: Claude reads the deck with its plan (and writes one for a deck started by hand) and the player's other cards in
 * its colors, with wildcards cards to craft too, and suggests the next cards while the deck has free slots, swaps once it is full.
 * Every change is checked on the server; here each is made on its own with its button (or all at once), with Undo. The player comments on
 * any change or on all of them, and Claude revises the suggestions: every earlier round, with what was made of it and the comments on it,
 * goes with the question.
 */
export default function SuggestPanel({ custom, deck, onOpenEntry }: { custom: CustomDeckDto; deck: DeckDto; onOpenEntry: (entry: EntryDto) => void }) {
  const s = useAppState();
  const t = useT();
  const full = deck.totalCards >= 60;
  const format = custom.format ?? s.format;
  const arena = isArenaFormat(format);
  const [budget, setBudget] = useState(readBudget);
  const [count, setCount] = useState(() => Number(readPref('build.suggest', suggestSteps, '10')));
  const [maxChanges, setMaxChanges] = useState(() => Number(readPref('improve.changes', changeSteps, '8')));
  const [request, setRequest] = useState('');
  const [status, setStatus] = useState<AiStatus | 'idle' | 'error'>('idle');
  const [error, setError] = useState<string | null>(null);
  const [result, setResult] = useState<ChangesDto | null>(null);
  /** Changes made from this result, by index. */
  const [done, setDone] = useState<number[]>([]);
  /** The player's comments on this result's changes, by index, and on all of them. */
  const [comments, setComments] = useState<Record<number, string>>({});
  const [comment, setComment] = useState('');
  /** The earlier rounds this result revises, oldest first. */
  const [rounds, setRounds] = useState<SuggestRoundDto[]>([]);
  /** Whether the question asked last revises the suggestions: its progress and errors show under the comments. */
  const [revising, setRevising] = useState(false);
  const [busy, setBusy] = useState(false);
  const run = useRef(0);

  useEffect(
    () => () => {
      run.current++;
    },
    [],
  );

  if (s.status?.ai === false) return <Alert severity="info">{t('ai.unavailable')}</Alert>;

  /** Claude's changes for the deck as it is now, revising the earlier rounds when there are any; null when there are none (the status says why). */
  async function ask(earlier: SuggestRoundDto[], refresh: boolean, current: () => boolean): Promise<ChangesDto | null> {
    if (arena) writeBudget(budget);
    if (full) writePref('improve.changes', String(maxChanges));
    else writePref('build.suggest', String(count));
    try {
      const response = await api.suggestCards({
        ...deckSource(s.source),
        format,
        lang: s.lang,
        colors: custom.colors,
        cards: custom.cards,
        pinned: custom.pinned,
        plan: custom.plan ?? null,
        budget: arena ? budget : null,
        maxCopies: full ? maxChanges : count,
        request: request.trim() || null,
        refresh,
        rounds: earlier.length > 0 ? earlier : null,
      });
      if (!current()) return null;
      if (response.status === 'ready' && response.changes) return response.changes;
      if (response.status !== 'running' || !response.jobId) {
        setStatus(response.status);
        return null;
      }
      const job = await waitForJob(response.jobId, () => !current());
      if (!current()) return null;
      if (job?.status === 'done' && job.changes) return job.changes;
      setStatus('failed');
      setError(job?.error ?? null);
    } catch (e) {
      if (current()) {
        setStatus('error');
        setError(e instanceof Error ? e.message : String(e));
      }
    }
    return null;
  }

  /** New suggestions; again (refresh) asks the same question anew, with the same earlier rounds. */
  async function suggest(refresh = false) {
    const id = ++run.current;
    const earlier = refresh ? rounds : [];
    setStatus('running');
    setError(null);
    setRevising(false);
    setResult(null);
    setDone([]);
    setComments({});
    setComment('');
    setRounds(earlier);
    const changes = await ask(earlier, refresh, () => run.current === id);
    if (changes) {
      setResult(changes);
      setStatus('ready');
    }
  }

  /** Claude revises the suggestions with the player's comments; until the revision comes, they stay as they are. */
  async function revise() {
    if (!result) return;
    const id = ++run.current;
    const earlier = [...rounds, suggestRound(result.changes, done, comments, comment)];
    setStatus('running');
    setError(null);
    setRevising(true);
    const changes = await ask(earlier, false, () => run.current === id);
    if (changes) {
      setRounds(earlier);
      setResult(changes);
      setDone([]);
      setComments({});
      setComment('');
      setStatus('ready');
    }
  }

  /** Makes the changes at these indexes, in order, as one save of the deck; Undo puts the deck back as it was. */
  async function make(indexes: number[]) {
    if (!result || indexes.length === 0) return;
    const previous = { cards: custom.cards, plan: custom.plan ?? null };
    let cards: DeckCardDto[] = custom.cards;
    for (const i of indexes) {
      const change = result.changes[i];
      cards = applyChange(cards, change, landsOf(deck, change));
    }
    setBusy(true);
    try {
      await saveCustomDeck(custom.id, { cards, plan: planAfter(result.plan, cards) });
      setDone((d) => [...d, ...indexes]);
      const first = result.changes[indexes[0]];
      const incoming = `${first.copies} ${first.card.name}`;
      const outgoing = first.out.map((c) => `${c.copies} ${c.name}`).join(', ');
      const text =
        indexes.length > 1 ? t('suggest.made', indexes.length) : outgoing ? t('improve.swap.done', outgoing, incoming) : t('improve.swap.added', incoming);
      toast(text, 'success', {
        label: t('undo'),
        run: () => {
          void saveCustomDeck(custom.id, previous);
          setDone((d) => d.filter((x) => !indexes.includes(x)));
        },
      });
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  const open = result ? result.changes.map((_, i) => i).filter((i) => !done.includes(i)) : [];
  const running = status === 'running';
  const canRevise = !!result && commented(suggestRound(result.changes, done, comments, comment));

  // The question's progress, or why it has no answer: under the comments when it revises the suggestions, under its buttons otherwise.
  const progress = (
    <>
      {running && (
        <>
          <Progress className="mt-2" />
          <p className="muted small mt-1">{t(revising ? 'suggest.revising' : 'suggest.running')}</p>
        </>
      )}
      {status === 'unavailable' && <Alert severity="info" className="mt-2">{t('ai.unavailable')}</Alert>}
      {status === 'limit' && <Alert severity="warning" className="mt-2">{t('ai.limit')}</Alert>}
      {status === 'signin' && (
        <Alert severity="info" className="mt-2">
          {t('ai.signin')}{' '}
          <button type="button" className="link-btn" onClick={() => void signIn(window.location.pathname + window.location.search)}>
            {t('account.signin')}
          </button>
        </Alert>
      )}
      {(status === 'failed' || status === 'error') && (
        <Alert severity="error" className="mt-2">
          {t(revising ? 'suggest.revise.failed' : 'suggest.failed', error ?? '')}
        </Alert>
      )}
    </>
  );

  // What the player said about the earlier rounds, to look back on.
  const earlier = rounds.flatMap((r, at) => [
    ...r.changes
      .filter((c) => c.comment)
      .map((c, i) => (
        <li key={`${at}.${i}`}>
          {c.copies}× <CardName name={c.card} />: {c.comment}
        </li>
      )),
    ...(r.comment
      ? [
          <li key={at}>
            {t('suggest.earlier.all')}: {r.comment}
          </li>,
        ]
      : []),
  ]);

  return (
    <>
      <Paper>
        <p className="mb-2">{t(full ? 'suggest.intro.full' : 'suggest.intro')}</p>
        <label className="field mb-2">
          <span className="muted small">{t('suggest.request')}</span>
          <input
            className="input"
            value={request}
            maxLength={400}
            onChange={(e) => setRequest(e.target.value)}
            placeholder={t(full ? 'suggest.request.full' : 'suggest.request.placeholder')}
            aria-label={t('suggest.request')}
          />
        </label>
        {arena && <BudgetPicker value={budget} onChange={setBudget} />}
        {full ? (
          <div className="row gap-2 mb-3">
            <span>{t('improve.changes')}</span>
            <QuantityStepper value={maxChanges} min={4} max={20} name={t('improve.changes')} onChange={(n) => setMaxChanges(n > maxChanges ? Math.min(20, maxChanges + 4) : Math.max(4, maxChanges - 4))} />
            <span>{t('improve.changes.unit')}</span>
          </div>
        ) : (
          <label className="row gap-2 mb-3">
            <span>{t('build.suggest.count')}</span>
            <select className="select auto" value={String(count)} onChange={(e) => setCount(Number(e.target.value))}>
              {suggestSteps.map((n) => (
                <option key={n} value={n}>
                  {n === '60' ? t('build.suggest.fill') : n}
                </option>
              ))}
            </select>
          </label>
        )}
        <div className="row gap-2">
          <button type="button" className="btn btn-filled" disabled={running} onClick={() => void suggest()}>
            <Icon name="sparkle" size={18} />
            {t(full ? 'improve.suggest' : 'build.suggest')}
          </button>
          {result && (
            <button type="button" className="btn btn-text" disabled={running} onClick={() => void suggest(true)}>
              {t('suggest.again')}
            </button>
          )}
        </div>
        {!revising && progress}
      </Paper>

      {result && (
        <>
          {!custom.plan && result.plan.plan && (
            <Paper flat className="review">
              <div className="overline">
                <Icon name="sparkle" size={14} /> {t('suggest.plan')} {result.plan.pace && <Chip outlined>{t('guide.pace.' + result.plan.pace)}</Chip>}
              </div>
              <p>{result.plan.plan}</p>
            </Paper>
          )}
          {result.changes.length === 0 ? (
            <Alert severity="info" className="mb-2">
              {t('suggest.none')}
            </Alert>
          ) : (
            <Paper className="paper-tight">
              <div className="row gap-2 px-2 pt-1">
                <h2 className="subtitle grow">
                  {t('improve.swaps', result.changes.length)} {rounds.length > 0 && <Chip outlined>{t('suggest.revised')}</Chip>}
                </h2>
                {open.length > 1 && (
                  <button type="button" className="btn btn-outlined btn-small" disabled={busy || running} onClick={() => void make(open)}>
                    {t('suggest.all', open.length)}
                  </button>
                )}
              </div>
              <p className="muted small px-2 mb-1">{t(result.free > 0 ? 'suggest.help.free' : 'improve.swaps.help', result.free)}</p>
              {result.changes.map((change, i) => (
                <ChangeLine
                  key={`${result.createdAt}.${i}`}
                  change={change}
                  deck={deck}
                  made={done.includes(i)}
                  disabled={busy || running}
                  action={t(change.out.length > 0 ? 'improve.swap.replace' : 'improve.swap.add')}
                  doneText={t('suggest.done')}
                  onMake={() => void make([i])}
                  onOpenEntry={onOpenEntry}
                  comment={comments[i] ?? ''}
                  onComment={(text) => setComments((c) => ({ ...c, [i]: text }))}
                />
              ))}
            </Paper>
          )}
          {open.length === 0 && result.changes.length > 0 && (
            <Alert severity="success" className="mb-2">
              {t('improve.swaps.done')}
            </Alert>
          )}
          {result.dropped.length > 0 && (
            <details className="details mb-2">
              <summary className="muted small">{t('suggest.dropped', result.dropped.length)}</summary>
              <ul className="small muted">
                {result.dropped.map((d, i) => (
                  <li key={i}>{d}</li>
                ))}
              </ul>
            </details>
          )}
          <Paper>
            {earlier.length > 0 && (
              <details className="details mb-2">
                <summary className="muted small">{t('suggest.earlier', earlier.length)}</summary>
                <ul className="small muted">{earlier}</ul>
              </details>
            )}
            <label className="field mb-2">
              <span>{t('suggest.comments')}</span>
              <textarea
                className="textarea suggest-comments"
                rows={2}
                value={comment}
                maxLength={1000}
                disabled={busy || running}
                placeholder={t('suggest.comments.placeholder')}
                onChange={(e) => setComment(e.target.value)}
              />
            </label>
            <div className="wrap gap-2">
              <button type="button" className="btn btn-filled" disabled={busy || running || !canRevise} onClick={() => void revise()}>
                <Icon name="sparkle" size={18} />
                {t('suggest.revise')}
              </button>
              <span className="muted small grow">{t('suggest.revise.help')}</span>
            </div>
            {revising && progress}
          </Paper>
        </>
      )}
    </>
  );
}
