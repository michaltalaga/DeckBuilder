import { setFormat } from '../actions';
import { useT } from '../i18n';
import { useAppState } from '../store';

/** Formats the analysis checks legality in (API keys): MTG Arena's constructed formats first, then paper's. */
const formats: [key: string, name: string][] = [
  ['standard', 'Standard'],
  ['historic', 'Historic'],
  ['timeless', 'Timeless'],
  ['pioneer', 'Pioneer'],
  ['modern', 'Modern'],
  ['legacy', 'Legacy'],
  ['vintage', 'Vintage'],
  ['pauper', 'Pauper'],
];

/**
 * The legality filter of the deck analysis; picking a format analyses the cards again. Given a value and onChange it drives
 * that instead: the format one deck is built for.
 */
export default function FormatSelect({ className = 'select', label, value, onChange }: { className?: string; label?: string; value?: string | null; onChange?: (format: string | null) => void }) {
  const s = useAppState();
  const t = useT();
  const current = (onChange ? value : s.format) ?? 'any';
  const pick = (key: string) => {
    const format = key === 'any' ? null : key;
    if (onChange) onChange(format);
    else void setFormat(format);
  };
  return (
    <select className={className} value={current} aria-label={label} onChange={(e) => pick(e.target.value)}>
      <option value="any">{t('settings.format.any')}</option>
      {formats.map(([key, name]) => (
        <option key={key} value={key}>
          {name}
        </option>
      ))}
    </select>
  );
}
