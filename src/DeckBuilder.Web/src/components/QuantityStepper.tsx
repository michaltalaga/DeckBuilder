import { useT } from '../i18n';
import { Icon } from './Icons';

/** − n + for the copies of a card. */
export default function QuantityStepper({ value, onChange, min = 0, max = 9999, name }: { value: number; onChange: (value: number) => void; min?: number; max?: number; name: string }) {
  const t = useT();
  return (
    <span className="qty">
      <button type="button" className="btn btn-icon qty-btn" aria-label={t('qty.less', name)} onClick={() => onChange(value - 1)} disabled={value <= min}>
        <Icon name="minus" size={16} />
      </button>
      <span className="qty-value" aria-live="polite">
        {value}
      </span>
      <button type="button" className="btn btn-icon qty-btn" aria-label={t('qty.more', name)} onClick={() => onChange(value + 1)} disabled={value >= max}>
        <Icon name="plus" size={16} />
      </button>
    </span>
  );
}
