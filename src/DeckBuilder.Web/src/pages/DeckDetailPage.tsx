import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router';
import { ensureDeck, refreshAnalysisIfStale, toast } from '../actions';
import CardDialog from '../components/CardDialog';
import CardRow from '../components/CardRow';
import ColorPips from '../components/ColorPips';
import { Icon } from '../components/Icons';
import ManaCurveChart from '../components/ManaCurveChart';
import { Alert, Chip, Paper, Progress } from '../components/Ui';
import { useT } from '../i18n';
import { useAppState } from '../store';
import type { EntryDto } from '../types';

export default function DeckDetailPage() {
  const { id = '' } = useParams();
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  const [open, setOpen] = useState<EntryDto | null>(null);
  const [exportText, setExportText] = useState<string | null>(null);

  const deck = s.analysis?.decks[id] ?? s.decks[id] ?? null;
  const unit = s.analysis?.ranked.find((r) => r.id === id) ?? null;
  const buildable = unit?.passesGate === true;

  useEffect(() => {
    void refreshAnalysisIfStale();
  }, []);

  useEffect(() => {
    setExportText(null);
    if (!deck && buildable) void ensureDeck(id);
  }, [id, deck, buildable]);

  const back = (
    <button type="button" className="btn btn-text mb-2" onClick={() => navigate('/decks')}>
      <Icon name="back" size={18} />
      {t('deck.back')}
    </button>
  );

  if (!deck) {
    const pending = s.analyzing || s.building === id || (buildable && !deck);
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

  async function copy(text: string) {
    setExportText(text);
    try {
      await navigator.clipboard.writeText(text);
      toast(t('deck.copied'), 'success');
    } catch {
      toast(t('deck.copyfail'), 'warning');
    }
  }

  const components: [string, number][] = [
    [t('deck.feasibility.engine'), deck.components.engine],
    [t('deck.feasibility.payoff'), deck.components.payoff],
    [t('deck.feasibility.fuel'), deck.components.fuel],
    [t('deck.feasibility.support'), deck.components.support],
    [t('deck.feasibility.depth'), deck.components.depth],
    [t('deck.feasibility.mana'), deck.components.mana],
  ];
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
      <div className="wrap gap-1 mb-3">
        <Chip color="primary">
          {t('decks.strength')} {Math.round(deck.strength)}
        </Chip>
        <Chip outlined>
          {t('decks.feasibility')} {Math.round(deck.feasibility)}
        </Chip>
        <Chip color="secondary">
          {t('decks.coherence')} {Math.round(deck.coherence)}
        </Chip>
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

      {deck.warnings.map((w, i) => (
        <Alert key={i} severity={w.kind === 'nocandidates' ? 'error' : 'warning'} className="mb-2">
          {w.text}
        </Alert>
      ))}

      <Paper>
        <h2 className="subtitle mb-1">{t('decks.feasibility')}</h2>
        {components.map(([label, value]) => (
          <div key={label} className="row gap-2 bar-row">
            <span className="bar-label muted">{label}</span>
            <Progress value={value} className="bar-track" />
            <span className="bar-value">{Math.round(value * 100)}%</span>
          </div>
        ))}
      </Paper>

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
                <span className={`pip pip-${b.color.toLowerCase()}`} /> {b.count} × {b.name}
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

      <CardDialog entry={open} onClose={() => setOpen(null)} />
    </>
  );
}
