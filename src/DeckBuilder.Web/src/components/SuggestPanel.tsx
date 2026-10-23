import { useEffect, useRef, useState } from 'react';
import * as api from '../api';
import { saveCustomDeck, signIn, toast } from '../actions';
import { applyChange, planAfter } from '../decks';
import { deckSource, isArenaFormat, waitForJob } from '../deckTools';
import { useT } from '../i18n';
import { readPref, writePref } from '../prefs';
import { useAppState } from '../store';
import type { AiStatus, ChangeDto, ChangesDto, CustomDeckDto, DeckCardDto, DeckDto, EntryDto } from '../types';
import BudgetPicker, { readBudget, writeBudget } from './BudgetPicker';
import { cardPreview, cardTap } from './CardPreview';
import { Icon } from './Icons';
import ManaCost from './ManaCost';
import QuantityStepper from './QuantityStepper';
import { Alert, Chip, Paper, Progress } from './Ui';

/** How many cards to ask for while the deck has free slots; 60 means as many as fit. */
const suggestSteps = ['5', '10', '20', '60'] as const;

const changeSteps = ['4', '8', '12', '16', '20'] as const;

/** The card a change brings in, as the card dialog shows it. */
export function changeEntry(c: ChangeDto): EntryDto {
  return {
    name: c.card.name,
    copies: c.copies,
    owned: c.owned,
    manaCost: c.card.manaCost,
    typeLine: c.card.typeLine,
    roles: c.roles,
    why: c.why,
    image: c.card.image,
    imageLarge: c.card.imageLarge,
    imageBack: c.card.imageBack,
    rarity: c.rarity,
  };
}

/** Whether the deck lists the card among its lands. */
function isLandIn(deck: DeckDto, name: string): boolean {
  return deck.lands.some((e) => e.name === name) || deck.basics.some((b) => b.name === name);
}

/**
 * Suggest and Improve: Claude reads the deck with its plan (and writes one for a deck started by hand) and the player's other cards in
 * its colors, with wildcards cards to craft too, and suggests the next cards while the deck has free slots, swaps once it is full.
 * Every change is checked on the server; here each is made on its own with its button (or all at once), with Undo.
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
  const [busy, setBusy] = useState(false);
  const run = useRef(0);

  useEffect(
    () => () => {
      run.current++;
    },
    [],
  );

  if (s.status?.ai === false) return <Alert severity="info">{t('ai.unavailable')}</Alert>;

  async function suggest(refresh = false) {
    const id = ++run.current;
    const current = () => run.current === id;
    setStatus('running');
    setError(null);
    setResult(null);
    setDone([]);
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
      });
      if (!current()) return;
      if (response.status === 'ready' && response.changes) {
        setResult(response.changes);
        setStatus('ready');
        return;
      }
      if (response.status !== 'running' || !response.jobId) {
        setStatus(response.status);
        return;
      }
      const job = await waitForJob(response.jobId, () => !current());
      if (!current()) return;
      if (job?.status === 'done' && job.changes) {
        setResult(job.changes);
        setStatus('ready');
      } else {
        setStatus('failed');
        setError(job?.error ?? null);
      }
    } catch (e) {
      if (current()) {
        setStatus('error');
        setError(e instanceof Error ? e.message : String(e));
      }
    }
  }

  /** Makes the changes at these indexes, in order, as one save of the deck; Undo puts the deck back as it was. */
  async function make(indexes: number[]) {
    if (!result || indexes.length === 0) return;
    const previous = { cards: custom.cards, plan: custom.plan ?? null };
    let cards: DeckCardDto[] = custom.cards;
    for (const i of indexes) {
      const change = result.changes[i];
      cards = applyChange(cards, change, (name) => (name === change.card.name ? /\bLand\b/.test(change.card.typeLine) : isLandIn(deck, name)));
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

  const entries = [...deck.creatures, ...deck.spells, ...deck.lands];
  const entryOf = (name: string) => entries.find((e) => e.name === name);
  const thumb = (image?: string | null) =>
    image ? <img className="card-thumb" src={image} alt="" loading="lazy" decoding="async" crossOrigin="anonymous" /> : <span className="card-thumb placeholder" />;
  const open = result ? result.changes.map((_, i) => i).filter((i) => !done.includes(i)) : [];

  const line = (change: ChangeDto, i: number) => {
    const made = done.includes(i);
    return (
      <div key={i} className={`swap${made ? ' swap-made' : ''}`}>
        <div className="swap-change">
          <div className="swap-side">
            {change.out.map((c) => {
              const e = entryOf(c.name);
              return (
                <span key={c.name} className="swap-card" {...cardTap(c.name, e?.imageLarge, e?.imageBack)}>
                  {thumb(e?.image)}
                  <span className="swap-name">
                    <span className="swap-copies">{c.copies}×</span> {c.name}
                  </span>
                </span>
              );
            })}
            {change.out.length === 0 && <span className="muted small">{t('improve.swap.room', change.copies)}</span>}
          </div>
          <Icon name="arrow" size={18} className="swap-arrow" />
          <div className="swap-side">
            <button type="button" className="swap-card" onClick={() => onOpenEntry(changeEntry(change))} {...cardPreview(change.card.name, change.card.imageLarge, change.card.imageBack)}>
              {thumb(change.card.image)}
              <span className="swap-name">
                <span className="swap-copies">{change.copies}×</span> {change.card.name} <ManaCost cost={change.card.manaCost} />
              </span>
            </button>
          </div>
          <button type="button" className="btn btn-filled btn-small swap-go" disabled={busy || made} onClick={() => void make([i])}>
            {made ? t('suggest.done') : t(change.out.length > 0 ? 'improve.swap.replace' : 'improve.swap.add')}
          </button>
        </div>
        <span className="card-sub swap-meta">
          {change.craft === 0 ? (
            <span className="badge badge-owned">{t('improve.owned')}</span>
          ) : (
            <span className={`badge rarity-${change.rarity}`}>
              {t('improve.craft', change.craft)} · {t('rarity.' + change.rarity)}
            </span>
          )}{' '}
          {change.roles.map((r) => (
            <span key={r} className="role-chip">
              {t('role.' + r)}
            </span>
          ))}
        </span>
        {change.why && (
          <span className="addition-why">
            <Icon name="sparkle" size={14} /> {change.why}
          </span>
        )}
      </div>
    );
  };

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
          <button type="button" className="btn btn-filled" disabled={status === 'running'} onClick={() => void suggest()}>
            <Icon name="sparkle" size={18} />
            {t(full ? 'improve.suggest' : 'build.suggest')}
          </button>
          {result && (
            <button type="button" className="btn btn-text" disabled={status === 'running'} onClick={() => void suggest(true)}>
              {t('suggest.again')}
            </button>
          )}
        </div>
        {status === 'running' && (
          <>
            <Progress className="mt-2" />
            <p className="muted small mt-1">{t('suggest.running')}</p>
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
            {t('suggest.failed', error ?? '')}
          </Alert>
        )}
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
                <h2 className="subtitle grow">{t('improve.swaps', result.changes.length)}</h2>
                {open.length > 1 && (
                  <button type="button" className="btn btn-outlined btn-small" disabled={busy} onClick={() => void make(open)}>
                    {t('suggest.all', open.length)}
                  </button>
                )}
              </div>
              <p className="muted small px-2 mb-1">{t(result.free > 0 ? 'suggest.help.free' : 'improve.swaps.help', result.free)}</p>
              {result.changes.map(line)}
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
        </>
      )}
    </>
  );
}
