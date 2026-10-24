import { useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router';
import { deleteCollection, dismissToast, saveCollection, setScope, signIn, toast } from '../actions';
import {
  cardGroups,
  cardSorts,
  colorFilters,
  countCopies,
  fileName,
  isFiltered,
  matchesFilter,
  sectionCards,
  sortCards,
  toCsv,
  toTextList,
  type CardSort,
  type ColorFilter,
} from '../collection';
import AddCardsSheet from '../components/AddCardsSheet';
import ArenaSyncSheet from '../components/ArenaSyncSheet';
import CollectionCardSheet from '../components/CollectionCardSheet';
import CollectionFormSheet from '../components/CollectionFormSheet';
import { Icon, kindIcon } from '../components/Icons';
import ImportSheet from '../components/ImportSheet';
import { cardPreview } from '../components/CardPreview';
import ManaCost from '../components/ManaCost';
import Menu, { type MenuItem } from '../components/Menu';
import QuantityStepper from '../components/QuantityStepper';
import Sheet from '../components/Sheet';
import { Alert, Progress } from '../components/Ui';
import { useT } from '../i18n';
import { usePref } from '../prefs';
import { useAppState } from '../store';
import type { CollectionCard } from '../types';
import { useCollectionEditor } from '../useCollectionEditor';

type SheetName = 'add' | 'import' | 'sync' | 'edit' | 'delete' | null;

const views = ['list', 'grid'] as const;

/** Cards rendered at first and added each time the end of the list comes into view. */
const pageSize = 120;

export default function CollectionDetailPage() {
  const { id = '' } = useParams();
  const [params] = useSearchParams();
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  const editor = useCollectionEditor(id, t('collection.error.save'));

  const [view, setView] = usePref('collection.view', views, 'list');
  const [sort, setSort] = usePref<CardSort>('collection.sort', cardSorts, 'type');
  const [query, setQuery] = useState(() => params.get('q') ?? '');
  const [colors, setColors] = useState<ColorFilter[]>([]);
  const [group, setGroup] = useState<string | null>(null);
  const [sheet, setSheet] = useState<SheetName>(null);
  const [openCardId, setOpenCardId] = useState<number | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [limit, setLimit] = useState(pageSize);
  const sentinel = useRef<HTMLDivElement>(null);

  useEffect(() => {
    setQuery(params.get('q') ?? '');
    setColors([]);
    setGroup(null);
    setSheet(null);
    setOpenCardId(null);
    // Only when another collection opens; the q parameter is read once.
  }, [id]);

  const cards = useMemo(() => editor.detail?.cards ?? [], [editor.detail]);
  const filter = useMemo(() => ({ query, colors, group }), [query, colors, group]);
  const sorted = useMemo(() => sortCards(cards.filter((c) => matchesFilter(c, filter)), sort), [cards, filter, sort]);
  const sections = useMemo(() => sectionCards(sorted, sort), [sorted, sort]);
  const groupCounts = useMemo(() => {
    const counts = new Map<string, number>();
    for (const card of cards) counts.set(card.group, (counts.get(card.group) ?? 0) + 1);
    return counts;
  }, [cards]);

  useEffect(() => setLimit(pageSize), [id, filter, sort, view]);

  useEffect(() => {
    const element = sentinel.current;
    if (!element || sorted.length <= limit) return;
    const observer = new IntersectionObserver((entries) => {
      if (entries.some((e) => e.isIntersecting)) setLimit((l) => l + pageSize);
    }, { rootMargin: '800px' });
    observer.observe(element);
    return () => observer.disconnect();
  }, [limit, sorted.length]);

  if (!s.user) {
    return (
      <Alert severity="info">
        <p className="mb-2">{t('collections.signin')}</p>
        {s.authAvailable && (
          <button type="button" className="btn btn-filled" onClick={() => void signIn(window.location.pathname)}>
            <span className="google-g">G</span>
            {t('account.signin.google')}
          </button>
        )}
      </Alert>
    );
  }

  const back = (
    <button type="button" className="btn btn-text back-btn" onClick={() => navigate('/')}>
      <Icon name="back" size={18} />
      {t('collection.back')}
    </button>
  );

  const detail = editor.detail;
  if (editor.loading || !detail) {
    return (
      <>
        {back}
        {editor.loading ? <Progress className="mt-3" /> : <Alert severity="info">{t('collection.notfound')}</Alert>}
      </>
    );
  }

  const copies = countCopies(cards);
  const filtered = isFiltered(filter);
  const openCard = openCardId === null ? null : (cards.find((c) => c.id === openCardId) ?? null);

  function clearFilters() {
    setQuery('');
    setColors([]);
    setGroup(null);
  }

  function toggleColor(color: ColorFilter) {
    setColors((current) => (current.includes(color) ? current.filter((c) => c !== color) : [...current, color]));
  }

  function changeQuantity(card: CollectionCard, quantity: number) {
    if (quantity <= 0) remove(card);
    else editor.setQuantity(card, quantity);
  }

  function remove(card: CollectionCard) {
    const restore = editor.add;
    const settled = editor.settled;
    editor.setQuantity(card, 0);
    setOpenCardId(null);
    toast(t('collection.removed', card.name), 'success', {
      label: t('undo'),
      run: () => {
        dismissToast();
        void settled(card.id)
          .then(() => restore(card.name, card.quantity))
          .catch(() => toast(t('collection.error.save'), 'error'));
      },
    });
  }

  async function copyList() {
    try {
      await navigator.clipboard.writeText(toTextList(cards));
      toast(t('collection.export.copied', t('count.cards', cards.length)), 'success');
    } catch {
      toast(t('collection.export.copyfail'), 'warning');
    }
  }

  function downloadCsv() {
    const url = URL.createObjectURL(new Blob([toCsv(cards)], { type: 'text/csv;charset=utf-8' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = fileName(detail!.name, 'csv');
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }

  async function saveEdit(name: string, kind: string) {
    try {
      await saveCollection(id, name, kind);
      editor.rename(name, kind);
      setSheet(null);
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    }
  }

  async function confirmDelete() {
    setDeleting(true);
    try {
      await deleteCollection(id);
      toast(t('collection.deleted', detail!.name), 'success');
      navigate('/');
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
      setDeleting(false);
    }
  }

  /** Claude builds a deck from this collection: the Decks page opens with its request box. */
  function showDecks() {
    void setScope([id]);
    navigate('/decks', { state: { add: 'claude' } });
  }

  const menu: MenuItem[] = [{ label: t('collection.edit'), icon: 'edit', onSelect: () => setSheet('edit') }];
  if (cards.length > 0) {
    menu.push({ label: t('collection.export.copy'), icon: 'copy', onSelect: () => void copyList() });
    menu.push({ label: t('collection.export.csv'), icon: 'download', onSelect: downloadCsv });
  }
  menu.push({ label: t('collection.delete'), icon: 'trash', danger: true, onSelect: () => setSheet('delete') });

  // Sections cut to the rendered budget.
  let budget = limit;
  const visible = sections
    .map((section) => {
      const shown = section.cards.slice(0, Math.max(0, budget));
      budget -= shown.length;
      return { ...section, shown };
    })
    .filter((section) => section.shown.length > 0);

  return (
    <>
      {back}
      <div className="page-head">
        <span className="kind-avatar large" aria-hidden="true">
          <Icon name={kindIcon(detail.kind)} size={22} />
        </span>
        <div className="page-head-main">
          <h1 className="title m-0">{detail.name}</h1>
          <p className="muted small m-0">
            {t('kind.' + detail.kind)} · {t('count.cards', cards.length)} · {t('count.copies', copies)}
          </p>
        </div>
        <Menu label={t('collection.more')} items={menu} />
      </div>
      {detail.kind === 'wishlist' && <p className="muted small mb-2">{t('collection.wishlist.note')}</p>}

      {cards.length === 0 ? (
        <div className="empty">
          <span className="empty-icon">
            <Icon name={kindIcon(detail.kind)} size={32} />
          </span>
          <h2 className="subtitle">{t('collection.empty.title')}</h2>
          <p className="muted">{t('collection.empty.text')}</p>
          <div className="wrap gap-2 center mt-2">
            <button type="button" className="btn btn-filled" onClick={() => setSheet('sync')}>
              <Icon name="gamepad" size={18} />
              {t('collection.arena.sync')}
            </button>
            <button type="button" className="btn btn-outlined" onClick={() => setSheet('import')}>
              <Icon name="upload" size={18} />
              {t('collection.empty.import')}
            </button>
            <button type="button" className="btn btn-outlined" onClick={() => setSheet('add')}>
              <Icon name="plus" size={18} />
              {t('collection.empty.add')}
            </button>
          </div>
        </div>
      ) : (
        <>
          <div className="action-row">
            <button type="button" className="action-btn" onClick={() => setSheet('add')}>
              <Icon name="plus" size={20} />
              {t('collection.add.cards')}
            </button>
            <button type="button" className="action-btn" onClick={() => setSheet('import')}>
              <Icon name="upload" size={20} />
              {t('collection.import')}
            </button>
            <button type="button" className="action-btn" onClick={() => setSheet('sync')}>
              <Icon name="gamepad" size={20} />
              {t('collection.arena.sync')}
            </button>
            <button type="button" className="action-btn" onClick={showDecks}>
              <Icon name="decks" size={20} />
              {t('collection.decks')}
            </button>
          </div>

          <div className="toolbar">
            <div className="toolbar-row">
              <label className="search-box grow">
                <Icon name="search" size={18} className="muted" />
                <input
                  className="search-input"
                  type="search"
                  value={query}
                  onChange={(e) => setQuery(e.target.value)}
                  placeholder={t('collection.filter.placeholder')}
                  aria-label={t('collection.filter.label')}
                  autoComplete="off"
                  spellCheck={false}
                />
              </label>
              <div className="segmented" role="group" aria-label={t('collection.view')}>
                <button type="button" aria-pressed={view === 'list'} title={t('collection.view.list')} aria-label={t('collection.view.list')} onClick={() => setView('list')}>
                  <Icon name="list" size={18} />
                </button>
                <button type="button" aria-pressed={view === 'grid'} title={t('collection.view.grid')} aria-label={t('collection.view.grid')} onClick={() => setView('grid')}>
                  <Icon name="grid" size={18} />
                </button>
              </div>
            </div>
            <div className="toolbar-row">
              <div className="color-filters" role="group" aria-label={t('collection.filter.colors')}>
                {colorFilters.map((c) => (
                  <button
                    key={c}
                    type="button"
                    className={`color-toggle ct-${c.toLowerCase()}`}
                    aria-pressed={colors.includes(c)}
                    title={t('color.' + c)}
                    aria-label={t('color.' + c)}
                    onClick={() => toggleColor(c)}
                  />
                ))}
              </div>
              <select className="select auto compact" value={group ?? ''} onChange={(e) => setGroup(e.target.value || null)} aria-label={t('collection.filter.type')}>
                <option value="">{t('collection.filter.alltypes')}</option>
                {cardGroups
                  .filter((g) => groupCounts.has(g))
                  .map((g) => (
                    <option key={g} value={g}>
                      {t('group.' + g)} ({groupCounts.get(g)})
                    </option>
                  ))}
              </select>
              <select className="select auto compact" value={sort} onChange={(e) => setSort(e.target.value as CardSort)} aria-label={t('collection.sort')}>
                {cardSorts.map((k) => (
                  <option key={k} value={k}>
                    {t('sort.' + k)}
                  </option>
                ))}
              </select>
            </div>
          </div>

          {filtered && (
            <p className="muted small filter-note">
              {t('collection.filter.showing', sorted.length, cards.length)}{' '}
              <button type="button" className="link-btn" onClick={clearFilters}>
                {t('collection.filter.clear')}
              </button>
            </p>
          )}

          {sorted.length === 0 ? (
            <div className="empty compact">
              <p className="muted">{t('collection.filter.none')}</p>
              <button type="button" className="btn btn-outlined" onClick={clearFilters}>
                {t('collection.filter.clear')}
              </button>
            </div>
          ) : view === 'list' ? (
            <div className="paper paper-tight card-list">
              {visible.map((section) => (
                <div key={section.group ?? 'all'}>
                  {section.group && (
                    <div className="group-head">
                      {t('group.' + section.group)} <span className="muted">({section.cards.length})</span>
                    </div>
                  )}
                  {section.shown.map((card) => (
                    <div key={card.id} className="card-row coll-card">
                      <button type="button" className="card-open" onClick={() => setOpenCardId(card.id)} {...cardPreview(card.name, card.imageLarge, card.imageBack)}>
                        {card.image ? <img className="card-thumb" src={card.image} alt="" loading="lazy" decoding="async" crossOrigin="anonymous" /> : <span className="card-thumb placeholder" />}
                        <span className="card-main">
                          <span className="card-name">
                            {card.name} <ManaCost cost={card.manaCost} />
                          </span>
                          <span className="card-sub">{card.typeLine}</span>
                        </span>
                      </button>
                      <QuantityStepper value={card.quantity} name={card.name} onChange={(q) => changeQuantity(card, q)} />
                    </div>
                  ))}
                </div>
              ))}
            </div>
          ) : (
            visible.map((section) => (
              <section key={section.group ?? 'all'} className="mb-3">
                {section.group && (
                  <div className="group-head">
                    {t('group.' + section.group)} <span className="muted">({section.cards.length})</span>
                  </div>
                )}
                <div className="card-grid">
                  {section.shown.map((card) => (
                    <button
                      key={card.id}
                      type="button"
                      className="grid-tile"
                      onClick={() => setOpenCardId(card.id)}
                      title={card.name}
                      {...cardPreview(card.name, card.imageLarge, card.imageBack)}
                    >
                      {card.image ? (
                        <img
                          src={card.image}
                          srcSet={card.imageLarge ? `${card.image} 146w, ${card.imageLarge} 488w` : undefined}
                          sizes="(min-width: 960px) 150px, 31vw"
                          alt={card.name}
                          loading="lazy"
                          decoding="async"
                          crossOrigin="anonymous"
                        />
                      ) : (
                        <span className="grid-placeholder">{card.name}</span>
                      )}
                      <span className="qty-badge">×{card.quantity}</span>
                    </button>
                  ))}
                </div>
              </section>
            ))
          )}
          {sorted.length > limit && (
            <div ref={sentinel} className="sentinel">
              <Progress />
            </div>
          )}
        </>
      )}

      <CollectionCardSheet card={openCard} editor={editor} onRemove={remove} onClose={() => setOpenCardId(null)} />
      <AddCardsSheet
        open={sheet === 'add'}
        editor={editor}
        onClose={() => setSheet(null)}
        onImport={() => setSheet('import')}
      />
      <ImportSheet open={sheet === 'import'} editor={editor} onClose={() => setSheet(null)} />
      <ArenaSyncSheet open={sheet === 'sync'} editor={editor} onClose={() => setSheet(null)} />
      <CollectionFormSheet
        open={sheet === 'edit'}
        title={t('collection.edit')}
        submitLabel={t('collection.save')}
        initialName={detail.name}
        initialKind={detail.kind}
        onSubmit={saveEdit}
        onClose={() => setSheet(null)}
      />
      <Sheet open={sheet === 'delete'} onClose={() => setSheet(null)} title={t('collection.delete.title', detail.name)}>
        <p>{cards.length > 0 ? t('collection.delete.text', `${t('count.cards', cards.length)}, ${t('count.copies', copies)}`) : t('collection.delete.empty')}</p>
        <div className="sheet-actions">
          <button type="button" className="btn btn-text" onClick={() => setSheet(null)}>
            {t('collection.cancel')}
          </button>
          <button type="button" className="btn btn-filled btn-danger" onClick={() => void confirmDelete()} disabled={deleting}>
            <Icon name="trash" size={18} />
            {t('collection.delete')}
          </button>
        </div>
      </Sheet>
    </>
  );
}
