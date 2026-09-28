import { useEffect, useMemo, useRef, useState } from 'react';
import * as api from '../api';
import { saveChangedDeck, restoreChangedDeck, signIn, toast } from '../actions';
import { deckList, deckSource, isArenaFormat, noWildcards, rarities, waitForJob, wildcardTotal, type Rarity } from '../deckTools';
import { useT } from '../i18n';
import { readPref, writePref } from '../prefs';
import { useAppState } from '../store';
import type { AdditionDto, AiStatus, DeckCardDto, DeckDto, EntryDto, ImproveResponse, ReviewDto, WildcardsDto } from '../types';
import { CardList, CardName, cardPreview, cardTap } from './CardPreview';
import { Icon } from './Icons';
import ManaCost from './ManaCost';
import QuantityStepper from './QuantityStepper';
import { Alert, Chip, Paper, Progress } from './Ui';

const presets: { key: string; budget: WildcardsDto }[] = [
  { key: 'owned', budget: noWildcards },
  { key: 'commons', budget: { common: 8, uncommon: 0, rare: 0, mythic: 0 } },
  { key: 'budget', budget: { common: 8, uncommon: 4, rare: 2, mythic: 0 } },
  { key: 'big', budget: { common: 12, uncommon: 8, rare: 6, mythic: 2 } },
];

const changeSteps = ['4', '8', '12', '16', '20'] as const;

/** How many cards to ask for when building a deck from scratch; 60 means as many as the deck has room for. */
const suggestSteps = ['5', '10', '20', '60'] as const;

const budgetKey = 'deckbuilder.pref.improve.wildcards';

/** The last budget used on this device. */
function readBudget(): WildcardsDto {
  try {
    const stored = JSON.parse(localStorage.getItem(budgetKey) ?? 'null') as WildcardsDto | null;
    if (stored && rarities.every((r) => Number.isInteger(stored[r]) && stored[r] >= 0 && stored[r] <= 60)) return stored;
  } catch {
    // fall back to the default
  }
  return presets[2].budget;
}

function writeBudget(budget: WildcardsDto): void {
  try {
    localStorage.setItem(budgetKey, JSON.stringify(budget));
  } catch {
    // storage unavailable: the budget lasts for the session
  }
}

/** A card of the menu as the card dialog shows it. */
export function additionEntry(a: AdditionDto): EntryDto {
  return {
    name: a.card.name,
    copies: a.copies,
    owned: a.owned,
    manaCost: a.card.manaCost,
    typeLine: a.card.typeLine,
    role: '',
    reason: a.reason,
    picks: [],
    tags: [],
    image: a.card.image,
    imageLarge: a.card.imageLarge,
    imageBack: a.card.imageBack,
    rarity: a.rarity,
  };
}

/** A deck the player builds card by card: its pinned cards (never cut) and how a changed list is kept (returns Undo). */
export interface Building {
  pinned: string[];
  /** The format the deck is built for; the suggestions stay legal in it. */
  format?: string | null;
  apply: (cards: DeckCardDto[]) => Promise<() => void>;
}

/** A suggested card: the copies suggested, whether it is among the ones picked for the player, and Claude's words about it. */
interface Suggestion {
  id: string;
  name: string;
  copies: number;
  picked: boolean;
  why?: string;
  flag?: string;
}

/** The engine's picks (or Claude's, once it has reviewed them) first, then the rest of what fits. */
function suggestionsOf(result: ImproveResponse, review: ReviewDto | null): Suggestion[] {
  const why = new Map([...(review?.others ?? []), ...(review?.picks ?? [])].map((p) => [p.addition.id, p.why]));
  const flags = new Map((review?.flags ?? []).map((f) => [f.addition.id, f.why]));
  const picked = review && review.picks.length > 0 ? review.picks.map((p) => p.addition) : result.plan;
  const pickedIds = new Set(picked.map((a) => a.id));
  const rest = [...result.additions, ...(review?.others ?? []).map((p) => p.addition)].filter((a) => !pickedIds.has(a.id));
  const seen = new Set<string>();
  const list: Suggestion[] = [];
  for (const [a, isPicked] of [...picked.map((a) => [a, true] as const), ...rest.map((a) => [a, false] as const)]) {
    if (seen.has(a.id)) continue;
    seen.add(a.id);
    list.push({ id: a.id, name: a.card.name, copies: a.copies, picked: isPicked, why: why.get(a.id), flag: flags.get(a.id) });
  }
  return list;
}

/**
 * "Improve" and "Suggest": cards that work with more of the deck than the copies they replace, owned or crafted within a wildcard budget.
 * The engine lists them and picks its own set at once; Claude then reviews the list and its picks replace the engine's. Every suggestion
 * is a swap — the copies that go out, the card that comes in — made on its own with its button; after each one the rest are sized again
 * for the deck as it is then, so what a line shows is what its button does. Building a deck card by card, new cards fill empty slots
 * before anything is cut, and Claude may add cards the engine did not list.
 */
export default function ImprovePanel({ deck, onOpenEntry, building }: { deck: DeckDto; onOpenEntry: (entry: EntryDto) => void; building?: Building }) {
  const s = useAppState();
  const t = useT();
  const cards = useMemo(() => deckList(deck), [deck]);
  const cardsKey = JSON.stringify(cards);
  const [budget, setBudget] = useState<WildcardsDto>(readBudget);
  const [maxChanges, setMaxChanges] = useState(() => Number(readPref('improve.changes', changeSteps, '8')));
  const [suggestCount, setSuggestCount] = useState(() => Number(readPref('build.suggest', suggestSteps, '10')));
  /** Cards to ask for: a chosen number while building a deck, the change limit while improving one. */
  const wanted = building ? suggestCount : maxChanges;
  const [result, setResult] = useState<ImproveResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [reviewStatus, setReviewStatus] = useState<AiStatus | 'loading'>('off');
  const [review, setReview] = useState<ReviewDto | null>(null);
  const [reviewError, setReviewError] = useState<string | null>(null);
  /** The wildcards the suggestions were asked with; what the swaps made so far spent comes off it. */
  const [runBudget, setRunBudget] = useState<WildcardsDto>(noWildcards);
  const [spent, setSpent] = useState<WildcardsDto>(noWildcards);
  /** Suggestions already made in this run. */
  const [done, setDone] = useState<string[]>([]);
  /** Each suggestion as it can be made next, for the deck as it is: missing when it cannot come in now. */
  const [sized, setSized] = useState<Map<string, AdditionDto> | null>(null);
  /** The deck the lines were sized for: a line is pressed only when that is the deck on screen. */
  const [sizedFor, setSizedFor] = useState<string | null>(null);
  const [sizing, setSizing] = useState(false);
  /** The deck a swap was made from, until the changed deck is back: no other swap starts from a deck about to change. */
  const [changingFrom, setChangingFrom] = useState<string | null>(null);
  const [showOthers, setShowOthers] = useState(false);
  const run = useRef(0);

  const suggestions = useMemo(() => (result ? suggestionsOf(result, review) : []), [result, review]);
  const keep = useMemo(() => [...(building?.pinned ?? []), ...(review?.keep ?? [])], [building, review]);
  const left = useMemo(() => Object.fromEntries(rarities.map((r) => [r, Math.max(0, runBudget[r] - spent[r])])) as unknown as WildcardsDto, [runBudget, spent]);
  const format = building?.format ?? s.format;

  // A different deck starts over.
  useEffect(() => {
    run.current++;
    setResult(null);
    setReview(null);
    setReviewStatus('off');
    setDone([]);
    setSpent(noWildcards);
    setSized(null);
    setSizedFor(null);
    setChangingFrom(null);
    setShowOthers(false);
  }, [deck.id]);

  useEffect(
    () => () => {
      run.current++;
    },
    [],
  );

  // The suggestions sized for the deck as it is now: at first, after each swap (and its undo), and after changes made elsewhere.
  const sizeRun = useRef(0);
  useEffect(() => {
    const open = suggestions.filter((x) => !done.includes(x.id));
    if (!result || open.length === 0) return;
    const id = ++sizeRun.current;
    const sizedKey = cardsKey;
    setSizing(true);
    api
      .sizeSwaps({
        ...deckSource(s.source),
        format,
        lang: s.lang,
        unitId: deck.id,
        cards,
        additions: open.map((x) => ({ id: x.id, name: x.name, copies: x.copies })),
        budget: left,
        keep,
      })
      .then((r) => {
        if (sizeRun.current !== id) return;
        setSized(new Map(r.additions.map((a) => [a.id, a])));
        setSizedFor(sizedKey);
      })
      .catch((e: unknown) => {
        if (sizeRun.current === id) toast(e instanceof Error ? e.message : String(e), 'error');
      })
      .finally(() => {
        if (sizeRun.current === id) setSizing(false);
      });
    // Sized again when the suggestions or the deck change; the wildcards spent and the swaps made change together with the deck.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [suggestions, cardsKey]);

  if (!isArenaFormat(s.format)) return <Alert severity="info">{t('improve.format')}</Alert>;

  async function suggest() {
    const id = ++run.current;
    const current = () => run.current === id;
    setLoading(true);
    setError(null);
    setResult(null);
    setReview(null);
    setReviewError(null);
    setDone([]);
    setSpent(noWildcards);
    setSized(null);
    setSizedFor(null);
    setChangingFrom(null);
    setShowOthers(false);
    setRunBudget(budget);
    writeBudget(budget);
    if (building) writePref('build.suggest', String(suggestCount));
    else writePref('improve.changes', String(maxChanges));
    try {
      const response = await api.improveDeck({
        ...deckSource(s.source),
        format,
        lang: s.lang,
        unitId: deck.id,
        cards,
        budget,
        maxChanges: wanted,
        review: s.status?.ai === true,
        keep: building?.pinned ?? null,
      });
      if (!current()) return;
      setResult(response);
      setReviewStatus(response.reviewStatus);
      if (response.reviewStatus === 'ready' && response.review) setReview(response.review);
      if (response.reviewStatus === 'running' && response.jobId) {
        const job = await waitForJob(response.jobId, () => !current());
        if (!current()) return;
        if (job?.status === 'done' && job.review) {
          setReview(job.review);
          setReviewStatus('ready');
        } else {
          setReviewStatus('failed');
          setReviewError(job?.error ?? null);
        }
      }
    } catch (e) {
      if (current()) setError(e instanceof Error ? e.message : String(e));
    } finally {
      if (current()) setLoading(false);
    }
  }

  /** Makes one swap: the engine cuts what the line said, the deck is kept, and Undo puts it back. */
  async function swap(x: Suggestion, a: AdditionDto) {
    const id = run.current;
    setChangingFrom(cardsKey);
    try {
      const resolved = await api.resolveDeck({
        ...deckSource(s.source),
        format,
        lang: s.lang,
        unitId: deck.id,
        cards,
        additions: [{ name: a.card.name, copies: a.copies }],
        keep,
      });
      let undo: () => void;
      if (building) {
        undo = await building.apply(resolved.cards);
      } else {
        const previous = await saveChangedDeck(deck.id, resolved.cards);
        undo = () => void restoreChangedDeck(deck.id, previous);
      }
      const rarity = a.rarity as Rarity;
      setDone((d) => [...d, x.id]);
      setSpent((w) => ({ ...w, [rarity]: w[rarity] + a.craft }));
      const incoming = `${a.copies} ${a.card.name}`;
      const outgoing = resolved.cuts.map((c) => `${c.copies} ${c.name}`).join(', ');
      toast(outgoing ? t('improve.swap.done', outgoing, incoming) : t('improve.swap.added', incoming), 'success', {
        label: t('undo'),
        run: () => {
          undo();
          if (run.current !== id) return;
          setDone((d) => d.filter((y) => y !== x.id));
          setSpent((w) => ({ ...w, [rarity]: Math.max(0, w[rarity] - a.craft) }));
        },
      });
    } catch (e) {
      setChangingFrom(null);
      toast(e instanceof Error ? e.message : String(e), 'error');
    }
  }

  const presetKey = presets.find((p) => rarities.every((r) => p.budget[r] === budget[r]))?.key ?? null;
  const setRarity = (r: Rarity, n: number) => setBudget((b) => ({ ...b, [r]: Math.max(0, Math.min(60, n)) }));
  const entries = [...deck.creatures, ...deck.spells, ...deck.lands];
  const entryOf = (name: string) => entries.find((e) => e.name === name);
  /** No swap while the deck is being changed or the lines are being sized for it: a line could still show the deck before. */
  const locked = sizing || changingFrom === cardsKey || sizedFor !== cardsKey;
  const open = suggestions.filter((x) => !done.includes(x.id));
  const picked = open.filter((x) => x.picked);
  const more = open.filter((x) => !x.picked && sized?.has(x.id));
  const madeAll = suggestions.some((x) => x.picked) && picked.length === 0;

  const thumb = (image?: string | null) =>
    image ? <img className="card-thumb" src={image} alt="" loading="lazy" decoding="async" crossOrigin="anonymous" /> : <span className="card-thumb placeholder" />;

  /** A card the swap takes out: tapping it shows the card. */
  const outgoing = (c: DeckCardDto) => {
    const e = entryOf(c.name);
    return (
      <span key={c.name} className="swap-card" {...cardTap(c.name, e?.imageLarge, e?.imageBack)}>
        {thumb(e?.image)}
        <span className="swap-name">
          <span className="swap-copies">{c.copies}×</span> {c.name}
        </span>
      </span>
    );
  };

  const line = (x: Suggestion) => {
    const a = sized?.get(x.id);
    if (!a) {
      // A picked card that cannot come in any more stays listed, saying why; the rest that fits just drops out.
      return (
        <div key={x.id} className="swap swap-gone">
          <span className="swap-name">
            <span className="swap-copies">{x.copies}×</span> <CardName name={x.name} />
          </span>
          <span className="muted small">{sized ? t('improve.swap.unavailable') : ''}</span>
        </div>
      );
    }
    const room = a.cuts.length === 0;
    // Copies that go into empty slots rather than in place of a card: a deck short of 60 fills those first.
    const free = a.copies - a.cuts.reduce((n, c) => n + c.copies, 0);
    return (
      <div key={x.id} className="swap">
        <div className="swap-change">
          <div className="swap-side">
            {a.cuts.map(outgoing)}
            {free > 0 && <span className="muted small">{t('improve.swap.room', free)}</span>}
          </div>
          <Icon name="arrow" size={18} className="swap-arrow" />
          <div className="swap-side">
            <button type="button" className="swap-card" onClick={() => onOpenEntry(additionEntry(a))} {...cardPreview(a.card.name, a.card.imageLarge, a.card.imageBack)}>
              {thumb(a.card.image)}
              <span className="swap-name">
                <span className="swap-copies">{a.copies}×</span> {a.card.name} <ManaCost cost={a.card.manaCost} />
              </span>
            </button>
          </div>
          {s.user && (
            <button type="button" className="btn btn-filled btn-small swap-go" disabled={locked} onClick={() => void swap(x, a)}>
              {t(room ? 'improve.swap.add' : 'improve.swap.replace')}
            </button>
          )}
        </div>
        <span className="card-sub swap-meta">
          {a.craft === 0 ? (
            <span className="badge badge-owned">{t('improve.owned')}</span>
          ) : (
            <span className={`badge rarity-${a.rarity}`}>
              {t('improve.craft', a.craft)} · {t('rarity.' + a.rarity)}
            </span>
          )}{' '}
          {a.kind === 'synergy' && a.synergyGain > 0 && <span className="gain">+{a.synergyGain.toFixed(1)}</span>} {a.reason}
        </span>
        {x.why && (
          <span className="addition-why">
            <Icon name="sparkle" size={14} /> {x.why}
          </span>
        )}
        {x.flag && <span className="addition-flag">⚑ {x.flag}</span>}
      </div>
    );
  };

  /** Lines of one section; lands for the mana base are told apart from the rest only when both are there. */
  const group = (list: Suggestion[]) => {
    const isMana = (x: Suggestion) => sized?.get(x.id)?.kind === 'mana';
    const spells = list.filter((x) => !isMana(x));
    const lands = list.filter(isMana);
    if (spells.length === 0 || lands.length === 0) return list.map(line);
    return (
      <>
        <div className="overline px-2 mt-1">{t('improve.synergy')}</div>
        {spells.map(line)}
        <div className="overline px-2 mt-2">{t('improve.mana')}</div>
        {lands.map(line)}
      </>
    );
  };

  return (
    <>
      <Paper>
        <p className="mb-2">{t(building ? 'build.intro' : 'improve.intro')}</p>
        <div className="overline">{t('improve.wildcards')}</div>
        <p className="muted small mb-2">{t('improve.wildcards.help')}</p>
        <div className="wrap gap-1 mb-2">
          {presets.map((p) => (
            <Chip key={p.key} color={presetKey === p.key ? 'primary' : 'default'} outlined={presetKey !== p.key} onClick={() => setBudget(p.budget)}>
              {t('improve.preset.' + p.key)}
            </Chip>
          ))}
        </div>
        <div className="wildcards mb-2">
          {rarities.map((r) => (
            <label key={r} className="wildcard">
              <span className={`rarity-dot rarity-${r}`} />
              <span className="wildcard-name">{t('rarity.' + r)}</span>
              <QuantityStepper value={budget[r]} min={0} max={60} name={t('rarity.' + r)} onChange={(n) => setRarity(r, n)} />
            </label>
          ))}
        </div>
        {building ? (
          <label className="row gap-2 mb-3">
            <span>{t('build.suggest.count')}</span>
            <select className="select auto" value={String(suggestCount)} onChange={(e) => setSuggestCount(Number(e.target.value))}>
              {suggestSteps.map((n) => (
                <option key={n} value={n}>
                  {n === '60' ? t('build.suggest.fill') : n}
                </option>
              ))}
            </select>
          </label>
        ) : (
          <div className="row gap-2 mb-3">
            <span>{t('improve.changes')}</span>
            <QuantityStepper value={maxChanges} min={4} max={20} name={t('improve.changes')} onChange={(n) => setMaxChanges(n > maxChanges ? Math.min(20, maxChanges + 4) : Math.max(4, maxChanges - 4))} />
            <span>{t('improve.changes.unit')}</span>
          </div>
        )}
        <button type="button" className="btn btn-filled" disabled={loading} onClick={() => void suggest()}>
          <Icon name="sparkle" size={18} />
          {t(building ? 'build.suggest' : 'improve.suggest')}
        </button>
        {loading && !result && <Progress className="mt-2" />}
        {error && (
          <Alert severity="error" className="mt-2">
            {error}
          </Alert>
        )}
      </Paper>

      {result && reviewStatus === 'running' && (
        <Paper flat>
          <Progress className="mb-1" />
          <p className="muted small">{t(building ? 'build.reviewing' : 'improve.reviewing')}</p>
        </Paper>
      )}
      {result && reviewStatus === 'failed' && <Alert severity="warning" className="mb-2">{t('improve.review.failed', reviewError ?? '')}</Alert>}
      {result && reviewStatus === 'signin' && <Alert severity="info" className="mb-2">{t('improve.review.signin')}</Alert>}
      {result && reviewStatus === 'limit' && <Alert severity="warning" className="mb-2">{t('ai.limit')}</Alert>}
      {review && (
        <Paper flat className="review">
          <div className="overline">
            <Icon name="sparkle" size={14} /> {t('improve.reviewed')}
          </div>
          <p>{review.summary}</p>
          {review.keep.length > 0 && (
            <p className="muted small mt-1">
              {t('improve.keep', '')}
              <CardList cards={review.keep.map((name) => ({ name, copies: 0 }))} />
            </p>
          )}
          {(review.dropped?.length ?? 0) > 0 && (
            <p className="muted small mt-1">
              {t('build.dropped', '')}
              <CardList cards={review.dropped!.map((name) => ({ name, copies: 0 }))} />
            </p>
          )}
        </Paper>
      )}

      {result && suggestions.length === 0 && reviewStatus !== 'running' && (
        <Alert severity="info" className="mb-2">
          {wildcardTotal(budget) === 0 ? t('improve.none.owned') : t('improve.none')}
        </Alert>
      )}

      {result && suggestions.length > 0 && (
        <>
          {!s.user && (
            <Alert severity="info" className="mb-2">
              {t('improve.signin.swap')}{' '}
              <button type="button" className="link-btn" onClick={() => void signIn(window.location.pathname + window.location.search)}>
                {t('account.signin')}
              </button>
            </Alert>
          )}
          {!sized && <Progress className="mb-2" />}
          {sized && (
            <>
              {picked.length > 0 && (
                <Paper className="paper-tight">
                  <h2 className="subtitle px-2 pt-1">{t('improve.swaps', picked.length)}</h2>
                  <p className="muted small px-2 mb-1">{t('improve.swaps.help')}</p>
                  {group(picked)}
                </Paper>
              )}
              {madeAll && (
                <Alert severity="success" className="mb-2">
                  {t('improve.swaps.done')}
                </Alert>
              )}
              {!madeAll && picked.length === 0 && reviewStatus !== 'running' && (
                <Alert severity="info" className="mb-2">
                  {t('improve.swaps.none')}
                </Alert>
              )}
              {wildcardTotal(spent) > 0 && (
                <p className="muted small mb-2">
                  {t(
                    'improve.left',
                    rarities
                      .filter((r) => runBudget[r] > 0)
                      .map((r) => `${t('rarity.' + r)} ${left[r]}`)
                      .join(' · '),
                  )}
                </p>
              )}
              {more.length > 0 && (
                <Paper className="paper-tight">
                  <details className="details others" open={showOthers || picked.length === 0} onToggle={(e) => setShowOthers((e.currentTarget as HTMLDetailsElement).open)}>
                    <summary className="px-2">{t('improve.others', more.length)}</summary>
                    {group(more)}
                  </details>
                </Paper>
              )}
            </>
          )}
        </>
      )}
    </>
  );
}
