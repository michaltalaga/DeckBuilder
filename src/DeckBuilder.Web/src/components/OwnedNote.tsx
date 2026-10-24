import { useNavigate } from 'react-router';
import { useT } from '../i18n';
import { ownedState } from '../owned';
import { hasCollection, useAppState } from '../store';

/**
 * The copies of a card the player owns against the copies the deck plays: "3 owned", "2 owned · not enough" or "not owned". Nothing
 * for basic lands, which a deck plays without owning them, nor before the player's cards are known (no collection).
 */
export default function OwnedNote({ copies, owned, typeLine }: { copies: number; owned: number; typeLine?: string | null }) {
  const s = useAppState();
  const t = useT();
  const state = ownedState(copies, owned, typeLine);
  if (!state || !hasCollection(s)) return null;
  return <span className={`owned owned-${state}`}>{state === 'none' ? t('owned.none') : t(state === 'short' ? 'owned.short' : 'owned.copies', owned)}</span>;
}

/** Why no owned copies show: without a collection the player's cards are not known. Points to the Collections page to import them. */
export function OwnedHint() {
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  if (hasCollection(s) || s.analyzing) return null;
  return (
    <p className="muted small mt-2">
      {t('owned.unknown')}{' '}
      <button type="button" className="link-btn" onClick={() => navigate('/')}>
        {t('nav.collection')}
      </button>
    </p>
  );
}
