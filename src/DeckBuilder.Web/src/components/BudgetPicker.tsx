import { noWildcards, rarities, type Rarity } from '../deckTools';
import { useT } from '../i18n';
import type { WildcardsDto } from '../types';
import QuantityStepper from './QuantityStepper';
import { Chip } from './Ui';

const presets: { key: string; budget: WildcardsDto }[] = [
  { key: 'owned', budget: noWildcards },
  { key: 'commons', budget: { common: 8, uncommon: 0, rare: 0, mythic: 0 } },
  { key: 'budget', budget: { common: 8, uncommon: 4, rare: 2, mythic: 0 } },
  { key: 'big', budget: { common: 12, uncommon: 8, rare: 6, mythic: 2 } },
];

const budgetKey = 'deckbuilder.pref.improve.wildcards';

/** The last budget used on this device; none at first. */
export function readBudget(): WildcardsDto {
  try {
    const stored = JSON.parse(localStorage.getItem(budgetKey) ?? 'null') as WildcardsDto | null;
    if (stored && rarities.every((r) => Number.isInteger(stored[r]) && stored[r] >= 0 && stored[r] <= 60)) return stored;
  } catch {
    // fall back to the default
  }
  return noWildcards;
}

export function writeBudget(budget: WildcardsDto): void {
  try {
    localStorage.setItem(budgetKey, JSON.stringify(budget));
  } catch {
    // storage unavailable: the budget lasts for the session
  }
}

/** The MTG Arena wildcards the player is willing to spend on cards they do not own: presets, and a stepper per rarity. */
export default function BudgetPicker({ value, onChange }: { value: WildcardsDto; onChange: (budget: WildcardsDto) => void }) {
  const t = useT();
  const presetKey = presets.find((p) => rarities.every((r) => p.budget[r] === value[r]))?.key ?? null;
  const setRarity = (r: Rarity, n: number) => onChange({ ...value, [r]: Math.max(0, Math.min(60, n)) });
  return (
    <>
      <div className="overline">{t('improve.wildcards')}</div>
      <p className="muted small mb-2">{t('improve.wildcards.help')}</p>
      <div className="wrap gap-1 mb-2">
        {presets.map((p) => (
          <Chip key={p.key} color={presetKey === p.key ? 'primary' : 'default'} outlined={presetKey !== p.key} onClick={() => onChange(p.budget)}>
            {t('improve.preset.' + p.key)}
          </Chip>
        ))}
      </div>
      <div className="wildcards mb-2">
        {rarities.map((r) => (
          <label key={r} className="wildcard">
            <span className={`rarity-dot rarity-${r}`} />
            <span className="wildcard-name">{t('rarity.' + r)}</span>
            <QuantityStepper value={value[r]} min={0} max={60} name={t('rarity.' + r)} onChange={(n) => setRarity(r, n)} />
          </label>
        ))}
      </div>
    </>
  );
}
