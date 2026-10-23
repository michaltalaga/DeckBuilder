/** The spells of a deck by mana value 0, 1, 2, 3, 4 and 5+, as bars. */
export default function ManaCurveChart({ curve }: { curve: number[] }) {
  const max = Math.max(1, ...curve);
  return (
    <div className="curve">
      {curve.map((value, bucket) => (
        <div key={bucket} className="curve-col">
          <span className="curve-value">{value}</span>
          <div className="curve-bars">
            <div className="curve-bar" style={{ height: `${Math.round((100 * value) / max)}%` }} />
          </div>
          <span className="curve-label">{bucket >= curve.length - 1 ? '5+' : bucket}</span>
        </div>
      ))}
    </div>
  );
}
