import { useEffect, useRef, useState } from 'react';
import { addCollectionCard, moveCollectionCard, setCollectionCardQuantity, toast } from './actions';
import { getCollection } from './api';
import { countCopies } from './collection';
import type { CollectionCard, CollectionDetail } from './types';

export const maxCopies = 9999;

interface Pending {
  /** The quantity the user asked for last; sent once the request before it finished. */
  desired: number;
  done: Promise<void>;
}

export interface CollectionEditor {
  detail: CollectionDetail | null;
  loading: boolean;
  /** Replaces the whole collection, after an import. */
  replace(detail: CollectionDetail): void;
  rename(name: string, kind: string): void;
  /** Shows the new quantity at once and saves it in the background; zero removes the card. */
  setQuantity(card: CollectionCard, quantity: number): void;
  /** Adds copies by name and resolves with the card as stored; throws ApiError 422 for an unknown name. */
  add(name: string, quantity: number): Promise<CollectionCard>;
  /** Moves copies to another collection; resolves with what is left here (null when none). */
  move(card: CollectionCard, targetId: string, quantity: number): Promise<CollectionCard | null>;
  /** Resolves once the quantity changes queued for a card reached the server. */
  settled(cardId: number): Promise<void>;
}

function withCards(detail: CollectionDetail, cards: CollectionCard[]): CollectionDetail {
  return { ...detail, cards, cardCount: cards.length, copyCount: countCopies(cards) };
}

/** One collection and its edits: quantity changes are optimistic, and rapid taps on one card become one request at a time. */
export function useCollectionEditor(id: string, saveFailedText: string): CollectionEditor {
  const [detail, setDetail] = useState<CollectionDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const pending = useRef(new Map<number, Pending>());
  const shown = useRef(id);

  useEffect(() => {
    shown.current = id;
    let cancelled = false;
    setLoading(true);
    setDetail(null);
    void getCollection(id)
      .then((d) => {
        if (!cancelled) setDetail(d);
      })
      .catch(() => {
        if (!cancelled) setDetail(null);
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [id]);

  function patchCards(forId: string, update: (cards: CollectionCard[]) => CollectionCard[]) {
    if (shown.current !== forId) return;
    setDetail((d) => (d && d.id === forId ? withCards(d, update(d.cards)) : d));
  }

  async function reload(forId: string) {
    const fresh = await getCollection(forId).catch(() => null);
    if (shown.current === forId && fresh) setDetail(fresh);
  }

  async function sync(forId: string, cardId: number, entry: Pending): Promise<void> {
    let sent: number | null = null;
    try {
      while (sent !== entry.desired) {
        sent = entry.desired;
        await setCollectionCardQuantity(forId, cardId, sent);
        if (sent === 0) break;
      }
    } catch {
      toast(saveFailedText, 'error');
      await reload(forId);
    } finally {
      pending.current.delete(cardId);
    }
  }

  return {
    detail,
    loading,
    replace(next) {
      if (shown.current === next.id) setDetail(next);
    },
    rename(name, kind) {
      setDetail((d) => d && { ...d, name, kind });
    },
    setQuantity(card, quantity) {
      const next = Math.max(0, Math.min(maxCopies, Math.round(quantity)));
      patchCards(id, (cards) => (next === 0 ? cards.filter((c) => c.id !== card.id) : cards.map((c) => (c.id === card.id ? { ...c, quantity: next } : c))));
      const queued = pending.current.get(card.id);
      if (queued) {
        queued.desired = next;
        return;
      }
      const entry: Pending = { desired: next, done: Promise.resolve() };
      pending.current.set(card.id, entry);
      entry.done = sync(id, card.id, entry);
    },
    async add(name, quantity) {
      const forId = id;
      const result = await addCollectionCard(forId, name, quantity);
      const card = result.card!;
      patchCards(forId, (cards) => (cards.some((c) => c.id === card.id) ? cards.map((c) => (c.id === card.id ? card : c)) : [...cards, card]));
      return card;
    },
    async move(card, targetId, quantity) {
      const forId = id;
      await (pending.current.get(card.id)?.done ?? Promise.resolve());
      const result = await moveCollectionCard(forId, card.id, targetId, quantity);
      const left = result.from.card ?? null;
      patchCards(forId, (cards) => (left ? cards.map((c) => (c.id === card.id ? left : c)) : cards.filter((c) => c.id !== card.id)));
      return left;
    },
    settled(cardId) {
      return pending.current.get(cardId)?.done ?? Promise.resolve();
    },
  };
}
