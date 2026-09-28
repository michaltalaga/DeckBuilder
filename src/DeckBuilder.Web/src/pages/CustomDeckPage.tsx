import { useEffect, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router';
import { addLandsToCustomDeck, deleteCustomDeck, ensureCustomDeck, saveCustomDeck, signIn, toast } from '../actions';
import AddCardBox from '../components/AddCardBox';
import CardDialog from '../components/CardDialog';
import DeckImportSheet from '../components/DeckImportSheet';
import { CardName, cardPreview } from '../components/CardPreview';
import ColorPips from '../components/ColorPips';
import CraftList from '../components/CraftList';
import FormatSelect from '../components/FormatSelect';
import GuidePanel from '../components/GuidePanel';
import { Icon } from '../components/Icons';
import ImprovePanel from '../components/ImprovePanel';
import ManaCost from '../components/ManaCost';
import ManaCurveChart from '../components/ManaCurveChart';
import QuantityStepper from '../components/QuantityStepper';
import { Alert, Chip, Paper, Progress } from '../components/Ui';
import { deckColors, type DeckColor } from '../decks';
import { useT } from '../i18n';
import { useAppState } from '../store';
import type { CardHit, DeckCardDto, DeckDto, EntryDto } from '../types';

const tabs = ['cards', 'guide', 'improve'] as const;
type Tab = (typeof tabs)[number];

/** A deck built card by card: the player adds cards, the engine adds the lands, Claude suggests what comes next. */
export default function CustomDeckPage() {
  const { id = '' } = useParams();
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const [open, setOpen] = useState<EntryDto | null>(null);
  const [exportText, setExportText] = useState<string | null>(null);
  const [shown, setShown] = useState<DeckDto | null>(null);
  const [name, setName] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [textMode, setTextMode] = useState(false);
  const [busy, setBusy] = useState(false);

  const custom = s.custom?.[id] ?? null;
  const completed = s.customDecks[id] ?? null;
  const tab: Tab = (tabs as readonly string[]).includes(params.get('tab') ?? '') ? (params.get('tab') as Tab) : 'cards';

  useEffect(() => {
    if (custom && !completed) void ensureCustomDeck(id);
  }, [id, custom, completed]);

  // The last completed deck stays on screen while a change is completed again.
  useEffect(() => {
    if (completed) setShown(completed);
  }, [completed]);

  const back = (
    <button type="button" className="btn btn-text mb-2" onClick={() => navigate('/decks')}>
      <Icon name="back" size={18} />
      {t('deck.back')}
    </button>
  );

  if (!s.user) {
    return (
      <>
        {back}
        <Alert severity="info" className="mb-2">
          {t('build.signin')}
        </Alert>
        <button type="button" className="btn btn-filled" onClick={() => void signIn(window.location.pathname)}>
          {t('account.signin')}
        </button>
      </>
    );
  }
  if (s.custom === null) return <Progress />;
  if (!custom) {
    return (
      <>
        {back}
        <Alert severity="info">{t('deck.notfound')}</Alert>
      </>
    );
  }

  const deck = shown ?? completed;
  const chosen = custom.cards;
  const pinned = new Set(custom.pinned);
  const spellCopies = chosen.filter((c) => !isLand(deck, c.name)).reduce((n, c) => n + c.copies, 0);

  async function save(patch: Parameters<typeof saveCustomDeck>[1]) {
    setBusy(true);
    try {
      return await saveCustomDeck(id, patch);
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
      return null;
    } finally {
      setBusy(false);
    }
  }

  function setCopies(cardName: string, copies: number) {
    const cards = copies <= 0 ? chosen.filter((c) => c.name !== cardName) : chosen.map((c) => (c.name === cardName ? { ...c, copies } : c));
    void save({ cards, pinned: custom!.pinned.filter((p) => cards.some((c) => c.name === p)) });
  }

  function add(hit: CardHit) {
    const present = chosen.find((c) => c.name === hit.name);
    // One copy per tap: the player adds the next ones themselves.
    const cards = present ? chosen.map((c) => (c.name === hit.name ? { ...c, copies: Math.min(4, c.copies + 1) } : c)) : [...chosen, { name: hit.name, copies: 1 }];
    // A card the player picks by hand is the heart of the deck: suggestions never cut it.
    void save({ cards, pinned: pinned.has(hit.name) ? custom!.pinned : [...custom!.pinned, hit.name] });
    toast(t('build.added', hit.name), 'success');
  }

  async function fillLands() {
    setBusy(true);
    try {
      const added = await addLandsToCustomDeck(id);
      toast(added > 0 ? t('build.lands.added', added) : t('build.lands.none'), added > 0 ? 'success' : 'warning');
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  function togglePin(cardName: string) {
    void save({ pinned: pinned.has(cardName) ? custom!.pinned.filter((p) => p !== cardName) : [...custom!.pinned, cardName] });
  }

  function toggleColor(color: DeckColor) {
    const picked = custom!.colors.includes(color) ? custom!.colors.replace(color, '') : custom!.colors + color;
    void save({ colors: deckColors.filter((c) => picked.includes(c)).join('') });
  }

  async function rename() {
    const next = (name ?? '').trim();
    setName(null);
    if (next.length === 0 || next === custom!.name) return;
    await save({ name: next });
  }

  async function remove() {
    try {
      await deleteCustomDeck(id);
      toast(t('build.deleted'), 'success');
      navigate('/decks');
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    }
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

  /** Keeps the list Improve made: its spells, and the lands the player chose; the engine redoes the rest of the mana base. */
  async function applyList(cards: DeckCardDto[]): Promise<() => void> {
    const previous = { cards: custom!.cards, pinned: custom!.pinned };
    const lands = chosen.filter((c) => isLand(deck, c.name));
    const spells = cards.filter((c) => !isLand(deck, c.name) && !isBasic(c.name));
    const saved = await saveCustomDeck(id, { cards: [...spells, ...lands.filter((l) => !spells.some((c) => c.name === l.name))] });
    if (!saved) throw new Error(t('deck.notfound'));
    return () => void saveCustomDeck(id, previous);
  }

  const entries = deck ? [...deck.creatures, ...deck.spells] : [];
  const entryOf = (cardName: string) => entries.find((e) => e.name === cardName) ?? deck?.lands.find((e) => e.name === cardName);

  return (
    <>
      {back}
      <div className="row gap-2 mb-1">
        {name === null ? (
          <button type="button" className="title m-0 title-edit" onClick={() => setName(custom.name)} title={t('build.rename')}>
            {custom.name} <Icon name="edit" size={16} className="muted" />
          </button>
        ) : (
          <input
            className="input title-input"
            value={name}
            autoFocus
            maxLength={100}
            onChange={(e) => setName(e.target.value)}
            onBlur={() => void rename()}
            onKeyDown={(e) => {
              if (e.key === 'Enter') void rename();
              if (e.key === 'Escape') setName(null);
            }}
            aria-label={t('build.rename')}
          />
        )}
        {deck && <ColorPips colors={deck.colors} />}
      </div>
      <div className="toolbar-row mb-2">
        <div className="color-filters" role="group" aria-label={t('build.colors')}>
          {deckColors.map((c) => (
              <button
                key={c}
                type="button"
                className={`color-toggle ct-${c.toLowerCase()}`}
                aria-pressed={(deck?.colors ?? custom.colors).includes(c)}
                title={t('color.' + c)}
                aria-label={t('color.' + c)}
                onClick={() => toggleColor(c)}
              />
            ))}
        </div>
        <span className="muted small">{t('build.colors.help')}</span>
      </div>
      <div className="toolbar-row mb-2">
        <label className="row gap-2">
          <span className="muted small">{t('build.format')}</span>
          <FormatSelect className="select auto compact" label={t('build.format')} value={custom.format ?? null} onChange={(format) => void save({ format })} />
        </label>
        <span className="muted small">{t('build.format.help')}</span>
      </div>
      {deck && (
        <div className="wrap gap-1 mb-3">
          <Chip color="primary">
            {t('decks.synergy')} {Math.round(deck.synergy)}
          </Chip>
          <Chip color="secondary">{t('deck.links', deck.linksPerCard.toFixed(1))}</Chip>
          <Chip outlined>{t('build.count', deck.totalCards)}</Chip>
          <Chip outlined>
            {deck.landCount} {t('decks.lands')}
          </Chip>
          <Chip outlined>
            {t('deck.avgmv')} {deck.averageMv.toFixed(1)}
          </Chip>
        </div>
      )}
      {(busy || !completed) && <Progress className="mb-2" />}

      <div className="tabs mb-3" role="tablist">
        {tabs.map((x) => (
          <button key={x} type="button" role="tab" aria-selected={tab === x} className="tab" onClick={() => setTab(x)}>
            {t(x === 'improve' ? 'build.tab.suggest' : 'deck.tab.' + x)}
          </button>
        ))}
      </div>

      {tab !== 'cards' && spellCopies === 0 && <Alert severity="info">{t('build.first')}</Alert>}
      {tab === 'guide' && deck && spellCopies > 0 && <GuidePanel deck={deck} onOpenCard={(n) => setOpen(entryOf(n) ?? null)} format={custom.format ?? s.format} />}
      {tab === 'improve' && deck && spellCopies > 0 && (
        <ImprovePanel key={id} deck={deck} onOpenEntry={setOpen} building={{ pinned: custom.pinned, format: custom.format ?? s.format, apply: applyList }} />
      )}

      {tab === 'cards' && (
        <>
          <Paper>
            <AddCardBox onAdd={add} placeholder={t('build.search')} have={(hit) => chosen.find((c) => c.name === hit.name)?.copies} format={custom.format ?? s.format} />
            {chosen.length === 0 && <p className="muted small mt-2">{t('build.empty')}</p>}
            <div className="row gap-2 mt-2">
              <button type="button" className="btn btn-text btn-small" onClick={() => setTextMode(true)}>
                <Icon name="edit" size={16} />
                {t('build.text')}
              </button>
            </div>
          </Paper>

          {deck?.warnings
            .filter((w) => w.kind !== 'wrongsize')
            .map((w, i) => (
              <Alert key={i} severity="warning" className="mb-2">
                {w.text}
              </Alert>
            ))}
          {deck && deck.totalCards < 60 && spellCopies > 0 && (
            <Alert severity="info" className="mb-2">
              {t('build.short', 60 - deck.totalCards)}{' '}
              <button type="button" className="link-btn" onClick={() => setTab('improve')}>
                {t('build.suggest')}
              </button>
            </Alert>
          )}
          {deck && deck.totalCards > 60 && (
            <Alert severity="warning" className="mb-2">
              {t('build.over', deck.totalCards - 60)}
            </Alert>
          )}

          {deck && <CraftList deck={deck} onOpen={setOpen} />}

          {chosen.length > 0 && (
            <Paper className="paper-tight">
              <h2 className="subtitle px-2 pt-1">{t('build.spells', spellCopies)}</h2>
              {chosen
                .filter((c) => !isLand(deck, c.name))
                .map((c) => {
                  const e = entryOf(c.name);
                  return (
                    <div key={c.name} className="build-row">
                      <button type="button" className="card-open" onClick={() => e && setOpen(e)} {...cardPreview(c.name, e?.imageLarge, e?.imageBack)}>
                        {e?.image ? <img className="card-thumb" src={e.image} alt="" loading="lazy" decoding="async" crossOrigin="anonymous" /> : <span className="card-thumb placeholder" />}
                        <span className="card-main">
                          <span className="card-name">
                            {c.name} {e && <ManaCost cost={e.manaCost} />}
                          </span>
                          <span className="card-sub">{e?.reason ?? ''}</span>
                        </span>
                      </button>
                      <button
                        type="button"
                        className={`btn btn-icon pin${pinned.has(c.name) ? ' on' : ''}`}
                        aria-pressed={pinned.has(c.name)}
                        title={t(pinned.has(c.name) ? 'build.unpin' : 'build.pin')}
                        aria-label={t(pinned.has(c.name) ? 'build.unpin' : 'build.pin')}
                        onClick={() => togglePin(c.name)}
                      >
                        <Icon name="pin" size={18} />
                      </button>
                      <QuantityStepper value={c.copies} min={0} max={4} name={c.name} onChange={(n) => setCopies(c.name, n)} />
                    </div>
                  );
                })}
            </Paper>
          )}

          {deck && spellCopies > 0 && (
            <Paper className="paper-tight">
              <h2 className="subtitle px-2 pt-1">
                {t('deck.lands')} ({deck.landCount})
              </h2>
              <p className="muted small px-2">{t('build.lands')}</p>
              <div className="px-2 py-2">
                <button type="button" className="btn btn-outlined" disabled={busy} onClick={() => void fillLands()}>
                  <Icon name="sparkle" size={18} />
                  {t('build.lands.add')}
                </button>
              </div>
              {deck.lands.map((e) => (
                <button key={e.name} type="button" className="card-row" onClick={() => setOpen(e)} {...cardPreview(e.name, e.imageLarge, e.imageBack)}>
                  {e.image ? <img className="card-thumb" src={e.image} alt="" loading="lazy" decoding="async" crossOrigin="anonymous" /> : <span className="card-thumb placeholder" />}
                  <span className="card-main">
                    <span className="card-name">{e.name}</span>
                    <span className="card-sub">{e.reason}</span>
                  </span>
                  <span className="card-copies">×{e.copies}</span>
                </button>
              ))}
              <div className="wrap gap-2 px-2 py-2">
                {deck.basics.map((b) => (
                  <Chip key={b.color} outlined>
                    <span className={`pip pip-${b.color.toLowerCase()}`} /> {b.count} × <CardName name={b.name} />
                  </Chip>
                ))}
              </div>
            </Paper>
          )}

          {deck && spellCopies > 0 && (
            <Paper>
              <h2 className="subtitle">{t('deck.curve')}</h2>
              <ManaCurveChart curve={deck.curve} target={deck.curveTarget} />
              <h2 className="subtitle mt-3 mb-2">{t('deck.export')}</h2>
              <div className="wrap gap-2">
                <button type="button" className="btn btn-outlined" onClick={() => setTextMode(true)}>
                  <Icon name="edit" size={18} />
                  {t('build.text')}
                </button>
                <button type="button" className="btn btn-filled" onClick={() => void copy(deck.export.arena)}>
                  <Icon name="copy" size={18} />
                  {t('deck.copy.arena')}
                </button>
                <button type="button" className="btn btn-outlined" onClick={() => void copy(deck.export.moxfield)}>
                  <Icon name="copy" size={18} />
                  {t('deck.copy.moxfield')}
                </button>
              </div>
              {exportText && <pre className="export-box mt-2">{exportText}</pre>}
            </Paper>
          )}

          <div className="mt-3">
            {confirmDelete ? (
              <span className="row gap-2">
                <span className="small">{t('build.delete.confirm')}</span>
                <button type="button" className="btn btn-filled btn-danger btn-small" onClick={() => void remove()}>
                  {t('build.delete')}
                </button>
                <button type="button" className="btn btn-text btn-small" onClick={() => setConfirmDelete(false)}>
                  {t('collection.cancel')}
                </button>
              </span>
            ) : (
              <button type="button" className="btn btn-text" onClick={() => setConfirmDelete(true)}>
                <Icon name="trash" size={18} />
                {t('build.delete')}
              </button>
            )}
          </div>
        </>
      )}

      {/* The deck as text, to edit or copy: the lines the Arena export would give, which the app reads back. */}
      <DeckImportSheet
        open={textMode}
        name={custom.name}
        into={id}
        text={deck && deck.totalCards > 0 ? deck.export.arena : `Deck\n${chosen.map((c) => `${c.copies} ${c.name}`).join('\n')}`}
        onClose={() => setTextMode(false)}
        onImported={() => setTextMode(false)}
      />

      <CardDialog entry={open} onClose={() => setOpen(null)} />
    </>
  );
}

/** Whether the completed deck lists the card among its lands. */
function isLand(deck: DeckDto | null, name: string): boolean {
  return !!deck && (deck.lands.some((e) => e.name === name) || deck.basics.some((b) => b.name === name));
}

function isBasic(name: string): boolean {
  return ['Plains', 'Island', 'Swamp', 'Mountain', 'Forest', 'Wastes'].includes(name);
}
