import { useState } from 'react';
import { useT } from '../i18n';
import type { ChangeDto, DeckDto, EntryDto } from '../types';
import { cardPreview, cardTap, imageByName } from './CardPreview';
import { Icon } from './Icons';
import ManaCost from './ManaCost';

/** The card a change brings in, as the card dialog shows it. */
export function changeEntry(c: ChangeDto): EntryDto {
  return {
    name: c.card.name,
    copies: c.copies,
    owned: c.owned,
    manaCost: c.card.manaCost,
    typeLine: c.card.typeLine,
    roles: c.roles,
    why: c.why,
    image: c.card.image,
    imageLarge: c.card.imageLarge,
    imageBack: c.card.imageBack,
    rarity: c.rarity,
  };
}

/** Which cards are lands, for making a change to the deck: the card it brings in by its type line, the others as the deck lists them. */
export function landsOf(deck: DeckDto, change: ChangeDto): (name: string) => boolean {
  return (name) => (name === change.card.name ? /\bLand\b/.test(change.card.typeLine) : deck.lands.some((e) => e.name === name));
}

/**
 * One change Claude proposes: the copies that go out (or the free slots it fills), the card that comes in, the button that makes it,
 * whether its copies are owned or crafted, the card's roles and why; with onComment, the player's comment on it.
 */
export default function ChangeLine({
  change,
  deck,
  made,
  disabled,
  action,
  doneText,
  onMake,
  onOpenEntry,
  comment,
  onComment,
}: {
  change: ChangeDto;
  deck: DeckDto;
  made: boolean;
  disabled: boolean;
  /** The button's text while the change is not made. */
  action: string;
  /** The button's text once it is. */
  doneText: string;
  onMake: () => void;
  onOpenEntry: (entry: EntryDto) => void;
  /** The player's comment on the change, for Claude to revise the suggestions with. */
  comment?: string;
  onComment?: (comment: string) => void;
}) {
  const t = useT();
  // The comment box opens from its link and stays while it holds a comment.
  const [writing, setWriting] = useState(false);
  const commenting = !!onComment && (writing || !!comment);
  const entries = [...deck.creatures, ...deck.spells, ...deck.lands];
  const entryOf = (name: string) => entries.find((e) => e.name === name);
  const thumb = (image?: string | null) =>
    image ? <img className="card-thumb" src={image} alt="" loading="lazy" decoding="async" crossOrigin="anonymous" /> : <span className="card-thumb placeholder" />;
  return (
    <div className={`swap${made ? ' swap-made' : ''}`}>
      <div className="swap-change">
        <div className="swap-side">
          {change.out.map((c) => {
            // A card the deck no longer plays (the change was made) shows by its name.
            const e = entryOf(c.name);
            return (
              <span key={c.name} className="swap-card" {...cardTap(c.name, e?.imageLarge, e?.imageBack)}>
                {thumb(e ? e.image : imageByName(c.name))}
                <span className="swap-name">
                  <span className="swap-copies">{c.copies}×</span> {c.name}
                </span>
              </span>
            );
          })}
          {change.out.length === 0 && <span className="muted small">{t('improve.swap.room', change.copies)}</span>}
        </div>
        <Icon name="arrow" size={18} className="swap-arrow" />
        <div className="swap-side">
          <button type="button" className="swap-card" onClick={() => onOpenEntry(changeEntry(change))} {...cardPreview(change.card.name, change.card.imageLarge, change.card.imageBack)}>
            {thumb(change.card.image)}
            <span className="swap-name">
              <span className="swap-copies">{change.copies}×</span> {change.card.name} <ManaCost cost={change.card.manaCost} />
            </span>
          </button>
        </div>
        <button type="button" className="btn btn-filled btn-small swap-go" disabled={disabled || made} onClick={onMake}>
          {made ? doneText : action}
        </button>
      </div>
      <span className="card-sub swap-meta">
        {change.craft === 0 ? (
          <span className="badge badge-owned">{t('improve.owned')}</span>
        ) : (
          <span className={`badge rarity-${change.rarity}`}>
            {t('improve.craft', change.craft)} · {t('rarity.' + change.rarity)}
          </span>
        )}{' '}
        {change.roles.map((r) => (
          <span key={r} className="role-chip">
            {t('role.' + r)}
          </span>
        ))}
        {onComment && !commenting && (
          <button type="button" className="link-btn swap-comment-btn" disabled={disabled} onClick={() => setWriting(true)}>
            <Icon name="comment" size={14} />
            {t('suggest.comment')}
          </button>
        )}
      </span>
      {change.why && (
        <span className="addition-why">
          <Icon name="sparkle" size={14} /> {change.why}
        </span>
      )}
      {onComment && commenting && (
        <input
          className="input swap-comment"
          value={comment ?? ''}
          maxLength={400}
          autoFocus={!comment}
          disabled={disabled}
          placeholder={t('suggest.comment.placeholder')}
          aria-label={t('suggest.comment.label', change.card.name)}
          onChange={(e) => onComment(e.target.value)}
          onBlur={() => setWriting(false)}
        />
      )}
    </div>
  );
}
