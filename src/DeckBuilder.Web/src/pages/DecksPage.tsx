import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router';
import { askIdeas, buildWithClaude, cancelBuild, createCustomDeck, moreIdeas, refreshAnalysisIfStale, setScope, signIn, toast, type BuildAsk } from '../actions';
import BudgetPicker, { readBudget, writeBudget } from '../components/BudgetPicker';
import { CardList } from '../components/CardPreview';
import ColorPips from '../components/ColorPips';
import DeckImportSheet from '../components/DeckImportSheet';
import FormatSelect from '../components/FormatSelect';
import { Icon } from '../components/Icons';
import { Alert, Chip, Paper, Progress } from '../components/Ui';
import { colorCode, deckColors, type DeckColor } from '../decks';
import { isArenaFormat, noWildcards } from '../deckTools';
import { formatAgo, useT } from '../i18n';
import { getState, hasCollection, scopeIds, useAppState } from '../store';
import type { DeckIdeaDto, WildcardsDto } from '../types';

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

/** Why Claude did not answer, in words: a status the server gave, or an error it reported. */
function refusal(t: (key: string, ...args: (string | number)[]) => string, status: string): string {
  if (status === 'unavailable') return t('ai.unavailable');
  if (status === 'limit') return t('ai.limit');
  if (status === 'signin') return t('ai.signin');
  if (status === 'no-cards') return t('build.claude.nocards');
  return t('build.claude.failed', status === 'failed' ? '' : status);
}

/** The request box: a deck in the player's own words, its format, colors and wildcards; Build, or ask what the cards can build. */
function BuildBox({ onBuilt }: { onBuilt: (id: string) => void }) {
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

  async function build(ask: BuildAsk, refresh = false) {
    if (arena) writeBudget(ask.budget);
    const id = await buildWithClaude(ask, refresh);
    if (id) onBuilt(id);
  }

  const ask = (): BuildAsk => ({ request: request.trim(), format: s.format, colors: colorCode(colors), budget: arena ? budget : noWildcards });

  return (
    <Paper className="build-box">
      <h2 className="subtitle">
        <Icon name="sparkle" size={18} /> {t('build.claude.title')}
      </h2>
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
            void build(ask());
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
        <button type="button" className="btn btn-filled" disabled={!ready || s.designing !== null} onClick={() => void build(ask())}>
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
    </Paper>
  );
}

/** What can I build? Claude's deck ideas for the whole collection; each builds with one button. */
function Ideas({ onBuild }: { onBuild: (idea: DeckIdeaDto) => void }) {
  const s = useAppState();
  const t = useT();
  if (!s.ideas && !s.ideasPending && !s.ideasError) return null;
  return (
    <section className="mb-3">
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

/** The decks the user keeps, newest first, and the buttons that start one by hand or from a pasted list. */
function DeckList() {
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  const [importing, setImporting] = useState(false);
  const decks = Object.values(s.custom ?? {}).sort((a, b) => b.updatedAt.localeCompare(a.updatedAt));
  async function start() {
    try {
      const id = await createCustomDeck({ name: t('build.newname', decks.length + 1) });
      navigate(`/my-decks/${id}`);
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    }
  }
  return (
    <>
      <div className="row gap-2 mb-1 mt-3">
        <div className="overline grow">
          {t('build.mine')} ({decks.length})
        </div>
        <button type="button" className="btn btn-outlined btn-small" onClick={() => setImporting(true)}>
          <Icon name="paste" size={16} />
          {t('build.import')}
        </button>
        <button type="button" className="btn btn-outlined btn-small" onClick={() => void start()}>
          <Icon name="plus" size={16} />
          {t('build.new')}
        </button>
      </div>
      <DeckImportSheet
        open={importing}
        name={t('build.newname', decks.length + 1)}
        onClose={() => setImporting(false)}
        onImported={(id) => {
          setImporting(false);
          navigate(`/my-decks/${id}`);
        }}
      />
      {!s.user && s.authAvailable && <p className="muted small mb-1">{t('build.device')}</p>}
      {decks.length === 0 && <p className="muted small mb-3">{t('build.none')}</p>}
      {decks.map((d) => {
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
      })}
    </>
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

  function built(id: string) {
    toast(t('build.claude.done', getState().custom?.[id]?.name ?? ''), 'success');
    navigate(`/my-decks/${id}`);
  }

  async function buildIdea(idea: DeckIdeaDto) {
    const budget = isArenaFormat(s.format) ? readBudget() : noWildcards;
    const id = await buildWithClaude({ request: idea.request, format: s.format, colors: colorCode(idea.colors), budget, label: idea.name });
    if (id) navigate(`/my-decks/${id}`);
  }

  return (
    <>
      <h1 className="title">{t('decks.title')}</h1>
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
      {hasCollection(s) && <BuildBox onBuilt={built} />}
      {hasCollection(s) && <Ideas onBuild={(idea) => void buildIdea(idea)} />}
      <DeckList />
    </>
  );
}
