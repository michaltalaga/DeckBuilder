import { rarities } from '../deckTools';
import { useT } from '../i18n';
import type { DeckDto, EntryDto } from '../types';
import { cardPreview } from './CardPreview';
import { Paper } from './Ui';

/** Copies of a changed deck the player does not own yet, by the wildcard crafting them takes on MTG Arena. */
export default function CraftList({ deck, onOpen }: { deck: DeckDto; onOpen: (entry: EntryDto) => void }) {
  const t = useT();
  const missing = [...deck.creatures, ...deck.spells, ...deck.lands].filter((e) => e.copies > e.owned);
  if (missing.length === 0) return null;
  const totals = rarities
    .map((r) => [r, missing.filter((e) => (e.rarity || 'mythic') === r).reduce((n, e) => n + e.copies - e.owned, 0)] as const)
    .filter(([, n]) => n > 0);
  return (
    <Paper className="paper-tight">
      <h2 className="subtitle px-2 pt-1">{t('deck.craft')}</h2>
      <p className="muted small px-2">{t('deck.craft.help')}</p>
      {rarities.map((r) => {
        const rows = missing.filter((e) => (e.rarity || 'mythic') === r);
        return rows.map((e) => (
          <button key={e.name} type="button" className="card-row" onClick={() => onOpen(e)} {...cardPreview(e.name, e.imageLarge, e.imageBack)}>
            <span className={`rarity-dot rarity-${r}`} />
            <span className="card-main">
              <span className="card-name">{e.name}</span>
              <span className="card-sub">
                {t('rarity.' + r)} · {t('deck.craft.owned', e.owned)}
              </span>
            </span>
            <span className="card-copies">×{e.copies - e.owned}</span>
          </button>
        ));
      })}
      <p className="small px-2 py-2">
        {t('deck.craft.total')}: {totals.map(([r, n]) => `${n} ${t('rarity.' + r)}`).join(' · ')}
      </p>
    </Paper>
  );
}
