/** Color identity as small discs; "C" is colorless. */
export default function ColorPips({ colors }: { colors: string }) {
  const letters = colors === 'C' || colors.length === 0 ? ['c'] : colors.toLowerCase().split('');
  return (
    <span className="pips" aria-label={colors}>
      {letters.map((c, i) => (
        <span key={i} className={`pip pip-${c}`} />
      ))}
    </span>
  );
}
