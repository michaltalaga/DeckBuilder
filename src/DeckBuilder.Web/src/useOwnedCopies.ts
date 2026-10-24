import { useEffect, useState } from 'react';
import { ownedCopies } from './api';
import { deckSource } from './deckTools';
import { hasCollection, useAppState, type Source } from './store';

/** The owned copies of each source looked at, by card name. Another import or changed collections make a new source, asked again. */
const known = new WeakMap<Source, Map<string, number>>();
const loading = new WeakMap<Source, Promise<void>>();

function load(source: Source): Promise<void> {
  let pending = loading.get(source);
  if (!pending) {
    pending = ownedCopies(deckSource(source))
      .then((cards) => {
        known.set(source, new Map(cards.map((c) => [c.name, c.copies])));
      })
      // Without them the page shows no owned copies; it asks again when opened next.
      .catch(() => undefined)
      .finally(() => loading.delete(source));
    loading.set(source, pending);
  }
  return pending;
}

/**
 * The copies the player owns of every card, by name, from the cards the decks are checked against: the counts the deck's own rows
 * show. Null while they load, and without a collection.
 */
export function useOwnedCopies(): Map<string, number> | null {
  const s = useAppState();
  const source = hasCollection(s) ? s.source : null;
  const [, setLoaded] = useState(0);

  useEffect(() => {
    if (!source || known.has(source)) return;
    let live = true;
    void load(source).then(() => {
      if (live) setLoaded((n) => n + 1);
    });
    return () => {
      live = false;
    };
  }, [source]);

  return source ? (known.get(source) ?? null) : null;
}
