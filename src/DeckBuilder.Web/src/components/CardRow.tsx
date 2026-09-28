import type { EntryDto } from '../types';
import { cardPreview } from './CardPreview';
import ManaCost from './ManaCost';

export default function CardRow({ entry, onOpen }: { entry: EntryDto; onOpen: (entry: EntryDto) => void }) {
  return (
    <button type="button" className="card-row" onClick={() => onOpen(entry)} {...cardPreview(entry.name, entry.imageLarge, entry.imageBack)}>
      {entry.image ? (
        <img className="card-thumb" src={entry.image} alt="" loading="lazy" decoding="async" crossOrigin="anonymous" />
      ) : (
        <span className="card-thumb placeholder" />
      )}
      <span className="card-main">
        <span className="card-name">
          {entry.name} <ManaCost cost={entry.manaCost} />
        </span>
        <span className="card-sub">{entry.reason}</span>
      </span>
      <span className="card-copies">×{entry.copies}</span>
    </button>
  );
}
