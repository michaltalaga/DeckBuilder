import { useEffect, useRef, useState } from 'react';
import { useLocation, useNavigate } from 'react-router';
import { askIdeas, buildWithClaude, cancelBuild, createCustomDeck, dismissToast, moreIdeas, refreshAnalysisIfStale, setScope, signIn, toast, type BuildAsk } from '../actions';
import BudgetPicker, { readBudget, writeBudget } from '../components/BudgetPicker';
import { CardList } from '../components/CardPreview';
import ColorPips from '../components/ColorPips';
import DeckImportSheet from '../components/DeckImportSheet';
import FormatSelect from '../components/FormatSelect';
import { Icon, type IconName } from '../components/Icons';
import Sheet from '../components/Sheet';
import { Alert, Chip, Paper, Progress } from '../components/Ui';
import { colorCode, deckColors, type DeckColor } from '../decks';
import { isArenaFormat, noWildcards } from '../deckTools';
import { formatAgo, useT, type Translate } from '../i18n';
import { getState, hasCollection, scopeIds, useAppState } from '../store';
import type { DeckIdeaDto, WildcardsDto } from '../types';

/** A way to make a deck, as the Add deck sheet offers them. */
type Way = 'claude' | 'import' | 'empty';

/** The collections Claude builds from: all of them, or the ones picked. */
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
    </div>
  );
}

/** Why Claude did not answer, in words: a status the server gave, or an error it reported. */
function refusal(t: Translate, status: string): string {
  if (status === 'unavailable') return t('ai.unavailable');
  if (status === 'limit') return t('ai.limit');
  if (status === 'signin') return t('ai.signin');
  if (status === 'no-cards') return t('build.claude.nocards');
  return t('build.claude.failed', status === 'failed' ? '' : status);
}

/** The request box: a deck in the player's own words, its format, colors and wildcards; Build, or ask what the cards can build. */
function BuildBox({ onBuild }: { onBuild: (ask: BuildAsk) => void }) {
  const s = useAppState();
  const t = useT();
  const [request, setRequest] = useState('');
  const [colors, setColors] = useState<DeckColor[]>([]);
  const [budget, setBudget] = useState<WildcardsDto>(readBudget);
  const arena = isArenaFormat(s.format);
  const ready = hasCollection(s) && s.status?.ai !== false;

  function toggle(c: DeckColor) {
    setColors((current) => (current.includes(c) ? current.filter((x) => x !== c) : [...current, c]));
  }

  function build() {
    if (arena) writeBudget(budget);
    onBuild({ request: request.trim(), format: s.format, colors: colorCode(colors), budget: arena ? budget : noWildcards });
  }

  return (
    <>
      <p className="muted small mb-2">{t('build.claude.help')}</p>
      <textarea
        className="textarea build-request"
        rows={2}
        maxLength={400}
        value={request}
        placeholder={t('build.claude.placeholder')}
        aria-label={t('build.claude.title')}
        onChange={(e) => setRequest(e.target.value)}
        onKeyDown={(e) => {
          if (e.key === 'Enter' && !e.shiftKey && ready && !s.designing) {
            e.preventDefault();
            build();
          }
        }}
      />
      <div className="toolbar-row mt-2 mb-2">
        <label className="row gap-2">
          <span className="muted small">{t('build.format')}</span>
          <FormatSelect className="select auto compact" label={t('build.format')} />
        </label>
        <div className="row gap-2">
          <span className="muted small">{t('build.claude.colors')}</span>
          <div className="color-filters" role="group" aria-label={t('build.claude.colors')}>
            {deckColors.map((c) => (
              <button
                key={c}
                type="button"
                className={`color-toggle ct-${c.toLowerCase()}`}
                aria-pressed={colors.includes(c)}
                title={t('color.' + c)}
                aria-label={t('color.' + c)}
                onClick={() => toggle(c)}
              />
            ))}
          </div>
          <span className="muted small">{colors.length === 0 ? t('build.claude.colors.open') : ''}</span>
        </div>
      </div>
      {arena && <BudgetPicker value={budget} onChange={setBudget} />}
      <div className="row gap-2 wrap">
        <button type="button" className="btn btn-filled" disabled={!ready || s.designing !== null} onClick={build}>
          <Icon name="sparkle" size={18} />
          {t('build.claude.run')}
        </button>
        <button type="button" className="btn btn-outlined" disabled={!ready || s.ideasPending !== null} onClick={() => void askIdeas(s.format, colorCode(colors))}>
          {t('ideas.run')}
        </button>
      </div>
      {s.designing && (
        <div className="mt-2">
          <Progress className="mb-1" />
          <p className="muted small">
            {s.designing.label ? t('build.claude.running', s.designing.label) : t('build.claude.running.any')}{' '}
            <button type="button" className="link-btn" onClick={cancelBuild}>
              {t('collection.cancel')}
            </button>
          </p>
        </div>
      )}
      {s.designError && (
        <Alert severity={s.designError === 'unavailable' || s.designError === 'signin' ? 'info' : 'warning'} className="mt-2">
          {refusal(t, s.designError)}
          {s.designError === 'signin' && (
            <>
              {' '}
              <button type="button" className="link-btn" onClick={() => void signIn(window.location.pathname)}>
                {t('account.signin')}
              </button>
            </>
          )}
        </Alert>
      )}
    </>
  );
}

/** What can I build? Claude's deck ideas for the whole collection; each builds with one button. */
function Ideas({ onBuild }: { onBuild: (idea: DeckIdeaDto) => void }) {
  const s = useAppState();
  const t = useT();
  if (!s.ideas && !s.ideasPending && !s.ideasError) return null;
  return (
    <section className="mt-3">
      <div className="row gap-2 mb-1">
        <div className="overline grow">{t('ideas.title')}</div>
        {s.ideas && !s.ideasPending && (
          <button type="button" className="btn btn-text btn-small" onClick={() => void moreIdeas()}>
            {t('ideas.again')}
          </button>
        )}
      </div>
      {s.ideasPending && (
        <>
          <Progress className="mb-1" />
          <p className="muted small mb-2">{t('ideas.running')}</p>
        </>
      )}
      {s.ideasError && (
        <Alert severity="warning" className="mb-2">
          {refusal(t, s.ideasError)}
        </Alert>
      )}
      {s.ideas?.ideas.map((idea, i) => (
        <Paper key={i} className="idea">
          <div className="row gap-2">
            <span className="subtitle grow">{idea.name}</span>
            <ColorPips colors={idea.colors} />
            {idea.pace && <Chip outlined>{t('guide.pace.' + idea.pace)}</Chip>}
          </div>
          <p className="mt-1">{idea.pitch}</p>
          {idea.keyCards.length > 0 && (
            <p className="muted small mt-1">
              {t('ideas.key')} <CardList cards={idea.keyCards.map((name) => ({ name, copies: 0 }))} />
            </p>
          )}
          <button type="button" className="btn btn-outlined btn-small mt-2" disabled={s.designing !== null} onClick={() => onBuild(idea)}>
            <Icon name="sparkle" size={16} />
            {t('ideas.build')}
          </button>
        </Paper>
      ))}
    </section>
  );
}

/** Claude builds a deck: the collections it builds from, the request box, and the deck ideas of the cards. */
function ClaudeSheet({ open, onClose, onBuild, onBuildIdea }: { open: boolean; onClose: () => void; onBuild: (ask: BuildAsk) => void; onBuildIdea: (idea: DeckIdeaDto) => void }) {
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  const hasCollections = s.user !== null && (s.collections?.length ?? 0) > 0;
  return (
    <Sheet open={open} onClose={onClose} title={t('build.claude.title')} className="sheet-tall">
      <ScopeBar />
      {s.status?.ai === false && (
        <Alert severity="info" className="mb-2">
          {t('ai.unavailable')}
        </Alert>
      )}
      {s.analyzing && <Progress className="mb-2" />}
      {!hasCollection(s) && !s.analyzing && (
        <Paper flat>
          <p className="mb-2">{hasCollections ? t('decks.scope.empty') : t('decks.empty')}</p>
          {!hasCollections && (
            <button type="button" className="btn btn-filled" onClick={() => navigate('/')}>
              {t('nav.collection')}
            </button>
          )}
        </Paper>
      )}
      {hasCollection(s) && <BuildBox onBuild={onBuild} />}
      {hasCollection(s) && <Ideas onBuild={onBuildIdea} />}
    </Sheet>
  );
}

/** The ways to make a deck: Claude builds one from a request, a deck list is pasted, or an empty deck is filled by hand. */
function AddDeckSheet({ open, onClose, onPick }: { open: boolean; onClose: () => void; onPick: (way: Way) => void }) {
  const s = useAppState();
  const t = useT();
  const noClaude = s.status?.ai === false;
  const ways: { way: Way; icon: IconName; hint: string; disabled?: boolean }[] = [
    { way: 'claude', icon: 'sparkle', hint: noClaude ? t('ai.unavailable') : t('decks.add.claude.hint'), disabled: noClaude },
    { way: 'import', icon: 'paste', hint: t('decks.add.import.hint') },
    { way: 'empty', icon: 'plus', hint: t('decks.add.empty.hint') },
  ];
  return (
    <Sheet open={open} onClose={onClose} title={t('decks.add.title')}>
      {ways.map((w) => (
        <button key={w.way} type="button" className="list-row" disabled={w.disabled} onClick={() => onPick(w.way)}>
          <span className="kind-avatar" aria-hidden="true">
            <Icon name={w.icon} size={20} />
          </span>
          <span className="list-main">
            <span className="list-title">{t('decks.add.' + w.way)}</span>
            <span className="muted small">{w.hint}</span>
          </span>
          <Icon name="chevron" className="muted" />
        </button>
      ))}
    </Sheet>
  );
}

/** The deck Claude is building, in the list until it is kept. */
function PendingDeck() {
  const s = useAppState();
  const t = useT();
  if (!s.designing) return null;
  return (
    <div className="pending-deck" role="status">
      <Icon name="sparkle" size={18} />
      <span className="pending-main">
        <span className="saved-deck-name">{s.designing.label || t('build.claude.title')}</span>
        <span className="muted small">{t('build.claude.pending')}</span>
        <Progress className="mt-1" />
      </span>
      <button type="button" className="btn btn-text btn-small" onClick={cancelBuild}>
        {t('collection.cancel')}
      </button>
    </div>
  );
}

/** The decks the user keeps, newest first, and Add deck: Claude builds one, a deck list is imported, or one is started by hand. */
export default function DecksPage() {
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  const location = useLocation();
  // A collection's "Build decks" opens Claude's sheet straight away.
  const [adding, setAdding] = useState<Way | 'choose' | null>(() => ((location.state as { add?: string } | null)?.add === 'claude' ? 'claude' : null));
  // Whether the player still looks at Claude's sheet: a deck built then opens; otherwise a toast says it is ready.
  const watching = useRef(false);
  const decks = Object.values(s.custom ?? {}).sort((a, b) => b.updatedAt.localeCompare(a.updatedAt));

  useEffect(() => {
    void refreshAnalysisIfStale();
    // The request to open Claude's sheet is spent: a reload does not open it again.
    if (location.state) navigate(location.pathname, { replace: true, state: null });
  }, []);

  useEffect(() => {
    watching.current = adding === 'claude';
    return () => {
      watching.current = false;
    };
  }, [adding]);

  /** Claude builds a deck and it is kept; the player may have left the sheet or the page meanwhile. */
  async function build(ask: BuildAsk) {
    const id = await buildWithClaude(ask);
    if (!id) {
      const error = getState().designError;
      if (error && !watching.current) toast(refusal(t, error), 'warning');
      return;
    }
    const done = t('build.claude.done', getState().custom?.[id]?.name ?? '');
    if (watching.current) {
      setAdding(null);
      toast(done, 'success');
      navigate(`/my-decks/${id}`);
      return;
    }
    toast(done, 'success', {
      label: t('build.claude.open'),
      run: () => {
        dismissToast();
        navigate(`/my-decks/${id}`);
      },
    });
  }

  function buildIdea(idea: DeckIdeaDto) {
    const budget = isArenaFormat(s.format) ? readBudget() : noWildcards;
    void build({ request: idea.request, format: s.format, colors: colorCode(idea.colors), budget, label: idea.name });
  }

  async function startEmpty() {
    setAdding(null);
    try {
      const id = await createCustomDeck({ name: t('build.newname', decks.length + 1) });
      navigate(`/my-decks/${id}`);
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    }
  }

  const addButton = (className?: string) => (
    <button type="button" className={`btn btn-filled${className ? ` ${className}` : ''}`} onClick={() => setAdding('choose')}>
      <Icon name="plus" size={18} />
      {t('decks.add')}
    </button>
  );

  return (
    <>
      <div className="page-head">
        <div className="page-head-main">
          <h1 className="title m-0">{t('decks.title')}</h1>
          {decks.length > 0 && <p className="muted small m-0">{t('count.decks', decks.length)}</p>}
        </div>
        {(decks.length > 0 || s.designing) && addButton()}
      </div>
      {!s.user && s.authAvailable && <p className="muted small mb-2">{t('build.device')}</p>}
      <PendingDeck />

      {s.custom === null ? (
        <Progress className="mt-3" />
      ) : decks.length === 0 ? (
        !s.designing && (
          <div className="empty">
            <span className="empty-icon">
              <Icon name="decks" size={32} />
            </span>
            <h2 className="subtitle">{t('decks.none.title')}</h2>
            <p className="muted">{t('decks.none.text')}</p>
            {addButton('mt-2')}
          </div>
        )
      ) : (
        decks.map((d) => {
          const copies = d.cards.reduce((n, c) => n + c.copies, 0);
          return (
            <button key={d.id} type="button" className="saved-deck" onClick={() => navigate(`/my-decks/${d.id}`)}>
              <span className="saved-deck-name">{d.name}</span>
              {d.colors && <ColorPips colors={d.colors} />}
              {d.plan?.pace && <span className="muted small">{t('guide.pace.' + d.plan.pace)}</span>}
              <span className="muted small">
                {t('build.cards', copies)} · {formatAgo(s.lang, d.updatedAt)}
              </span>
              <Icon name="chevron" size={18} className="muted" />
            </button>
          );
        })
      )}

      <AddDeckSheet open={adding === 'choose'} onClose={() => setAdding(null)} onPick={(way) => (way === 'empty' ? void startEmpty() : setAdding(way))} />
      <ClaudeSheet open={adding === 'claude'} onClose={() => setAdding(null)} onBuild={(ask) => void build(ask)} onBuildIdea={buildIdea} />
      <DeckImportSheet
        open={adding === 'import'}
        name={t('build.newname', decks.length + 1)}
        onClose={() => setAdding(null)}
        onImported={(id) => {
          setAdding(null);
          navigate(`/my-decks/${id}`);
        }}
      />
    </>
  );
}
