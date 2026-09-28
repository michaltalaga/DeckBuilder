import { useEffect, useRef, useState } from 'react';
import { searchCards } from './api';
import type { CardHit } from './types';

/** Hits per request; "Show more" asks for the next page. */
export const searchPageSize = 100;

export interface CardSearch {
  hits: CardHit[];
  /** How many cards matched in all; hits holds the pages fetched so far. */
  total: number;
  busy: boolean;
  /** True once the query is long enough to search. */
  active: boolean;
  more: () => void;
}

/** A card search that keeps its results while the player adds cards, and loads the next page on demand. */
export function useCardSearch(query: string, owned = false, format: string | null = null): CardSearch {
  const [hits, setHits] = useState<CardHit[]>([]);
  const [total, setTotal] = useState(0);
  const [busy, setBusy] = useState(false);
  const run = useRef(0);
  const text = query.trim();
  const active = text.length >= 2;

  useEffect(() => {
    const id = ++run.current;
    if (!active) {
      setHits([]);
      setTotal(0);
      setBusy(false);
      return;
    }
    setBusy(true);
    const timer = setTimeout(() => {
      void searchCards(text, { limit: searchPageSize, owned, format }).then((page) => {
        if (run.current !== id) return;
        setHits(page.cards);
        setTotal(page.total);
        setBusy(false);
      });
    }, 200);
    return () => clearTimeout(timer);
  }, [text, owned, format, active]);

  return {
    hits,
    total,
    busy,
    active,
    more() {
      if (busy || hits.length >= total) return;
      const id = run.current;
      setBusy(true);
      void searchCards(text, { limit: searchPageSize, offset: hits.length, owned, format }).then((page) => {
        if (run.current !== id) return;
        setHits((current) => [...current, ...page.cards.filter((c) => !current.some((x) => x.name === c.name))]);
        setTotal(page.total);
        setBusy(false);
      });
    },
  };
}
