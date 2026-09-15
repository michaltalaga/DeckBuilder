import { useT } from '../i18n';

export default function ManaCurveChart({ curve, target }: { curve: number[]; target: number[] }) {
  const t = useT();
  const max = Math.max(1, ...curve, ...target);
  return (
    <div className="curve">
      {curve.map((value, bucket) => (
        <div key={bucket} className="curve-col">
          <span className="curve-value">{value}</span>
          <div className="curve-bars">
            <div className="curve-bar" style={{ height: `${Math.round((100 * value) / max)}%` }} />
            <div className="curve-bar target" style={{ height: `${Math.round((100 * (target[bucket] ?? 0)) / max)}%` }} title={`${t('deck.target')}: ${target[bucket] ?? 0}`} />
          </div>
          <span className="curve-label">{bucket >= curve.length - 1 ? '5+' : bucket}</span>
        </div>
      ))}
    </div>
  );
}
