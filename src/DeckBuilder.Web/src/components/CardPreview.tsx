import { useEffect, useRef, useState, type ReactNode } from 'react';
import { useT } from '../i18n';
import { Icon } from './Icons';

// Card previews: anything that shows a card carries data-card (its name), and data-card-image / data-card-back when its large
// images are known. One set of listeners for the whole app shows the card next to the mouse pointer while it hovers one, and
// opens it as a dialog on a click or tap of the card's art (or of an element marked data-card-tap, such as a name in text) —
// touch screens have no hover, so the art is the preview everywhere.

const width = 250;
const height = Math.round((width * 680) / 488);
const gap = 18;

/** The normal-size Scryfall image for a small one (the CDN keeps both under the same path). */
export function normalImage(url: string | null | undefined): string | undefined {
  return url ? url.replace('/small/', '/normal/') : undefined;
}

/** Attributes marking an element as a card: it previews on hover, and its card art previews on click. */
export function cardPreview(name: string, image?: string | null, back?: string | null): Record<string, string> {
  const attrs: Record<string, string> = { 'data-card': name };
  if (image) attrs['data-card-image'] = image;
  if (back) attrs['data-card-back'] = back;
  return attrs;
}

/** The same for an element with no action of its own (a name in text, a row of search results): a click anywhere in it previews. */
export function cardTap(name: string, image?: string | null, back?: string | null): Record<string, string> {
  return { ...cardPreview(name, image, back), 'data-card-tap': '' };
}

/** A card named in text: hovering or clicking it shows the card. A span, because such a name often sits inside a button. */
export function CardName({ name, children }: { name: string; children?: ReactNode }) {
  return (
    <span className="card-mention" {...cardTap(name)}>
      {children ?? name}
    </span>
  );
}

/** A card's image by its name (a redirect to Scryfall's CDN), for a card whose own images are not at hand. */
export function imageByName(name: string, back = false): string {
  return `/api/cards/image?name=${encodeURIComponent(name)}${back ? '&back=true' : ''}`;
}

interface Shown {
  front: string;
  back?: string;
  x: number;
  y: number;
}

interface Opened {
  name: string;
  front: string;
  back?: string;
}

/** The card an element stands for, from its data-card attributes. */
function cardOf(el: HTMLElement): Opened {
  const name = el.dataset.card ?? '';
  return { name, front: el.dataset.cardImage || imageByName(name), back: el.dataset.cardBack };
}

export default function CardPreview() {
  const t = useT();
  const [shown, setShown] = useState<Shown | null>(null);
  const [failed, setFailed] = useState(false);
  const [opened, setOpened] = useState<Opened | null>(null);
  const [back, setBack] = useState(false);
  const [openFailed, setOpenFailed] = useState(false);
  const frame = useRef(0);
  const box = useRef<HTMLDivElement>(null);
  const dialog = useRef<HTMLDialogElement>(null);

  useEffect(() => {
    if (!window.matchMedia('(hover: hover) and (pointer: fine)').matches) return;
    let current: HTMLElement | null = null;
    let timer: ReturnType<typeof setTimeout> | undefined;
    let x = 0;
    let y = 0;

    const hide = () => {
      current = null;
      clearTimeout(timer);
      setShown(null);
    };
    const over = (e: PointerEvent) => {
      if (e.pointerType !== 'mouse') return;
      const el = (e.target as Element | null)?.closest<HTMLElement>('[data-card]') ?? null;
      if (el === current) return;
      hide();
      if (!el) return;
      current = el;
      x = e.clientX;
      y = e.clientY;
      timer = setTimeout(() => {
        if (current !== el) return;
        setFailed(false);
        setShown({ ...cardOf(el), x, y });
      }, 120);
    };
    const move = (e: PointerEvent) => {
      x = e.clientX;
      y = e.clientY;
      cancelAnimationFrame(frame.current);
      frame.current = requestAnimationFrame(() => setShown((s) => (s ? { ...s, x, y } : s)));
    };
    const out = (e: PointerEvent) => {
      if (!e.relatedTarget) hide();
    };
    document.addEventListener('pointerover', over);
    document.addEventListener('pointermove', move, { passive: true });
    document.addEventListener('pointerout', out);
    document.addEventListener('pointerdown', hide, true);
    window.addEventListener('scroll', hide, { capture: true, passive: true });
    window.addEventListener('blur', hide);
    return () => {
      document.removeEventListener('pointerover', over);
      document.removeEventListener('pointermove', move);
      document.removeEventListener('pointerout', out);
      document.removeEventListener('pointerdown', hide, true);
      window.removeEventListener('scroll', hide, { capture: true });
      window.removeEventListener('blur', hide);
      clearTimeout(timer);
      cancelAnimationFrame(frame.current);
    };
  }, []);

  // Clicks and taps. Listening on the way down lets the card art win over the button it sits in (a deck row, a search hit),
  // while every other part of that button keeps doing what it did.
  useEffect(() => {
    const open = (el: HTMLElement) => {
      setBack(false);
      setOpenFailed(false);
      setShown(null);
      setOpened(cardOf(el));
    };
    const click = (e: MouseEvent) => {
      if (e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
      const target = e.target as Element | null;
      const el = target?.closest<HTMLElement>('[data-card]');
      if (!el) return;
      if (!target?.closest('.card-thumb, [data-card-art]')) {
        if (el.dataset.cardTap === undefined) return;
        // A control inside the element (the Add button of a search hit) keeps its own click.
        const control = target?.closest('button, a, input, select, textarea');
        if (control && control !== el && el.contains(control)) return;
      }
      e.preventDefault();
      e.stopPropagation();
      open(el);
    };
    document.addEventListener('click', click, true);
    return () => document.removeEventListener('click', click, true);
  }, []);

  useEffect(() => {
    const el = dialog.current;
    if (!el) return;
    if (opened && !el.open) el.showModal();
    if (!opened && el.open) el.close();
  }, [opened]);

  // A manual popover lives in the top layer, above modal sheets and dialogs opened before it.
  const visible = !!shown && !failed;
  useEffect(() => {
    const el = box.current;
    if (!el || typeof el.showPopover !== 'function') return;
    const open = el.matches(':popover-open');
    if (visible && !open) el.showPopover();
    if (!visible && open) el.hidePopover();
  }, [visible]);

  let style: React.CSSProperties | undefined;
  if (shown) {
    const total = shown.back ? width * 2 + 8 : width;
    const left = shown.x + gap + total <= window.innerWidth ? shown.x + gap : Math.max(8, shown.x - gap - total);
    const top = Math.min(Math.max(8, shown.y - height / 2), window.innerHeight - height - 8);
    style = { left, top };
  }
  const face = opened && back && opened.back ? opened.back : opened?.front;
  return (
    <>
      <div ref={box} popover="manual" className="card-preview" style={style} aria-hidden="true">
        {visible && (
          <>
            <img src={shown.front} alt="" width={width} height={height} crossOrigin="anonymous" onError={() => setFailed(true)} />
            {shown.back && <img src={shown.back} alt="" width={width} height={height} crossOrigin="anonymous" />}
          </>
        )}
      </div>
      <dialog
        ref={dialog}
        className="card-pin"
        aria-label={opened?.name}
        onClose={() => setOpened(null)}
        onCancel={(e) => {
          // Escape: close through the state, so the dialog and the state never disagree.
          e.preventDefault();
          setOpened(null);
        }}
        onClick={(e) => {
          // A click on the backdrop or on the card itself dismisses it; the buttons below keep theirs.
          const target = e.target as Element;
          if (target === dialog.current || target.closest('.card-pin-image, .card-pin-name')) setOpened(null);
        }}
      >
        {opened && (
          <>
            {openFailed ? (
              <p className="card-pin-name">{opened.name}</p>
            ) : (
              <img className="card-pin-image" src={face} alt={opened.name} decoding="async" crossOrigin="anonymous" onError={() => setOpenFailed(true)} />
            )}
            <div className="card-pin-actions">
              {opened.back && !openFailed && (
                <button type="button" className="btn btn-text" onClick={() => setBack((b) => !b)}>
                  <Icon name="flip" size={18} />
                  {t('card.flip')}
                </button>
              )}
              <button type="button" className="btn btn-text" onClick={() => setOpened(null)}>
                {t('card.close')}
              </button>
            </div>
          </>
        )}
      </dialog>
    </>
  );
}

/** "3 Dawnwing Marshal, 1 Lorehold Charm": cards in running text, each showing the card on hover or on a click (no count when copies is 0). */
export function CardList({ cards }: { cards: { name: string; copies: number }[] }) {
  return (
    <>
      {cards.map((c, i) => (
        <span key={c.name}>
          {i > 0 && ', '}
          {c.copies > 0 && `${c.copies} `}
          <CardName name={c.name} />
        </span>
      ))}
    </>
  );
}
