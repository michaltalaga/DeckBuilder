import { useEffect, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router';
import { ensureDeck, ensureSavedDeck, forgetChangedDeck, refreshAnalysisIfStale, toast } from '../actions';
import CardDialog from '../components/CardDialog';
import { CardName } from '../components/CardPreview';
import CardRow from '../components/CardRow';
import ColorPips from '../components/ColorPips';
import CraftList from '../components/CraftList';
import GuidePanel from '../components/GuidePanel';
import { Icon } from '../components/Icons';
import ImprovePanel from '../components/ImprovePanel';
import ManaCurveChart from '../components/ManaCurveChart';
import { Alert, Chip, Paper, Progress } from '../components/Ui';
import { formatAgo, useT } from '../i18n';
import { useAppState } from '../store';
import type { DeckDto, EntryDto } from '../types';

const tabs = ['cards', 'guide', 'improve'] as const;
type Tab = (typeof tabs)[number];

export default function DeckDetailPage() {
  const { id = '' } = useParams();
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const [open, setOpen] = useState<EntryDto | null>(null);
  const [exportText, setExportText] = useState<string | null>(null);

  const [shown, setShown] = useState<DeckDto | null>(null);

  const saved = s.saved?.[id] ?? null;
  const generated = s.analysis?.decks[id] ?? s.decks[id] ?? null;
  const evaluated: DeckDto | null = saved ? (s.savedDecks[id] ?? null) : generated;
  // The last deck stays on screen while a changed list is evaluated again, so a change made from Improve keeps the panel where it was.
  useEffect(() => {
    if (evaluated) setShown(evaluated);
  }, [evaluated]);
  const deck = evaluated ?? (shown?.id === id && saved ? shown : null);
  const unit = s.analysis?.ranked.find((r) => r.id === id) ?? null;
  const buildable = unit?.passesGate === true;
  const tab: Tab = (tabs as readonly string[]).includes(params.get('tab') ?? '') ? (params.get('tab') as Tab) : 'cards';

  useEffect(() => {
    void refreshAnalysisIfStale();
  }, []);

  useEffect(() => {
    setExportText(null);
    if (saved) {
      if (!s.savedDecks[id]) void ensureSavedDeck(id);
    } else if (!generated && buildable) {
      void ensureDeck(id);
    }
  }, [id, saved, generated, buildable, s.savedDecks]);

  const back = (
    <button type="button" className="btn btn-text mb-2" onClick={() => navigate('/decks')}>
      <Icon name="back" size={18} />
      {t('deck.back')}
    </button>
  );

  if (!deck) {
    const pending = s.analyzing || s.building === id || (buildable && !generated) || (saved !== null && !s.savedDecks[id]);
    return (
      <>
        {back}
        {pending ? (
          <>
            <Progress className="mb-1" />
            <p className="muted small">{t('decks.analyzing')}</p>
          </>
        ) : (
          <Alert severity="info">{t('deck.notfound')}</Alert>
        )}
      </>
    );
  }

  function setTab(next: Tab) {
    const p = new URLSearchParams(params);
    if (next === 'cards') p.delete('tab');
    else p.set('tab', next);
    setParams(p, { replace: true });
  }

  async function copy(text: string) {
    setExportText(text);
    try {
      await navigator.clipboard.writeText(text);
      toast(t('deck.copied'), 'success');
    } catch {
      toast(t('deck.copyfail'), 'warning');
    }
  }

  async function revert() {
    try {
      await forgetChangedDeck(id);
      toast(t('deck.saved.reverted'), 'success');
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    }
  }

  const current = deck;
  const openByName = (name: string) => {
    const entry = [...current.creatures, ...current.spells, ...current.lands].find((e) => e.name === name);
    if (entry) setOpen(entry);
  };
  const creatureCopies = deck.creatures.reduce((n, e) => n + e.copies, 0);
  const spellCopies = deck.spells.reduce((n, e) => n + e.copies, 0);

  return (
    <>
      {back}
      <div className="row gap-2 mb-1">
        <h1 className="title m-0">{deck.name}</h1>
        <ColorPips colors={deck.colors} />
      </div>
      <p className="muted small mb-2">{deck.description}</p>
      {deck.summary && <p className="small mb-2">{deck.summary}</p>}
      <div className="wrap gap-1 mb-3">
        <Chip color="primary">
          {t('decks.synergy')} {Math.round(deck.synergy)}
        </Chip>
        <Chip color="secondary">{t('deck.links', deck.linksPerCard.toFixed(1))}</Chip>
        <Chip outlined>
          {deck.totalCards} {t('decks.cards')}
        </Chip>
        <Chip outlined>
          {deck.landCount} {t('decks.lands')}
        </Chip>
        <Chip outlined>
          {t('deck.avgmv')} {deck.averageMv.toFixed(1)}
        </Chip>
      </div>

      {saved && (
        <Alert severity="info" className="mb-2">
          {t('deck.saved', formatAgo(s.lang, saved.updatedAt))}{' '}
          <button type="button" className="link-btn" onClick={() => void revert()}>
            {t('deck.saved.revert')}
          </button>
        </Alert>
      )}

      <div className="tabs mb-3" role="tablist">
        {tabs.map((x) => (
          <button key={x} type="button" role="tab" aria-selected={tab === x} className="tab" onClick={() => setTab(x)}>
            {t('deck.tab.' + x)}
          </button>
        ))}
      </div>

      {tab === 'guide' && <GuidePanel deck={deck} onOpenCard={openByName} />}

      {tab === 'improve' && <ImprovePanel deck={deck} onOpenEntry={setOpen} />}

      {tab === 'cards' && (
        <>
          {deck.warnings.map((w, i) => (
            <Alert key={i} severity={w.kind === 'nocandidates' ? 'error' : 'warning'} className="mb-2">
              {w.text}
            </Alert>
          ))}

          <CraftList deck={deck} onOpen={setOpen} />

          <Paper className="paper-tight">
            <h2 className="subtitle px-2 pt-1">
              {t('deck.creatures')} ({creatureCopies})
            </h2>
            {deck.creatures.map((e, i) => (
              <CardRow key={i} entry={e} onOpen={setOpen} />
            ))}
          </Paper>

          <Paper className="paper-tight">
            <h2 className="subtitle px-2 pt-1">
              {t('deck.spells')} ({spellCopies})
            </h2>
            {deck.spells.map((e, i) => (
              <CardRow key={i} entry={e} onOpen={setOpen} />
            ))}
          </Paper>

          <Paper className="paper-tight">
            <h2 className="subtitle px-2 pt-1">
              {t('deck.lands')} ({deck.landCount})
            </h2>
            {deck.lands.map((e, i) => (
              <CardRow key={i} entry={e} onOpen={setOpen} />
            ))}
            <div className="px-2 py-2">
              <p className="muted small">{t('deck.pull')}</p>
              <div className="wrap gap-2 mt-1">
                {deck.basics.map((b) => (
                  <Chip key={b.color} outlined>
                    <span className={`pip pip-${b.color.toLowerCase()}`} /> {b.count} × <CardName name={b.name} />
                  </Chip>
                ))}
              </div>
            </div>
          </Paper>

          <Paper>
            <h2 className="subtitle">{t('deck.curve')}</h2>
            <ManaCurveChart curve={deck.curve} target={deck.curveTarget} />
            <h2 className="subtitle mt-3">{t('deck.sources')}</h2>
            <div className="wrap gap-2 mt-1">
              {deck.sources.map((src) => (
                <Chip key={src.color} outlined>
                  <span className={`pip pip-${src.color.toLowerCase()}`} /> {src.count}
                </Chip>
              ))}
            </div>
            <h2 className="subtitle mt-3">{t('deck.quotas')}</h2>
            {deck.quotas.map((q, i) => (
              <p key={i} className={q.have >= q.min ? 'small' : 'small warning-text'}>
                {q.label}: {q.have}/{q.min}
              </p>
            ))}
          </Paper>

          <Paper>
            <h2 className="subtitle mb-2">{t('deck.export')}</h2>
            <div className="wrap gap-2">
              <button type="button" className="btn btn-filled" onClick={() => void copy(deck.export.arena)}>
                <Icon name="copy" size={18} />
                {t('deck.copy.arena')}
              </button>
              <button type="button" className="btn btn-outlined" onClick={() => void copy(deck.export.moxfield)}>
                <Icon name="copy" size={18} />
                {t('deck.copy.moxfield')}
              </button>
              <button type="button" className="btn btn-outlined" onClick={() => void copy(deck.export.archidekt)}>
                <Icon name="copy" size={18} />
                {t('deck.copy.archidekt')}
              </button>
            </div>
            {exportText && <pre className="export-box mt-2">{exportText}</pre>}
          </Paper>
        </>
      )}

      <CardDialog entry={open} onClose={() => setOpen(null)} />
    </>
  );
}
