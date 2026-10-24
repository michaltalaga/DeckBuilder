import { Fragment, useEffect, useRef, useState } from 'react';
import { saveCustomDeck, signIn, toast } from '../actions';
import { clearChat, loadChat, restoreChat, retryChat, sendChat, setApplied } from '../chat';
import { applyChange, changesFit, planWithChange } from '../decks';
import { splitCardRefs } from '../deckTools';
import { useT } from '../i18n';
import { hasCollection, useAppState } from '../store';
import type { ChatMessageDto, CustomDeckDto, DeckDto, EntryDto } from '../types';
import { cardPreview, cardTap } from './CardPreview';
import ChangeLine, { changeEntry, landsOf } from './ChangeLine';
import { Icon } from './Icons';
import ManaCost from './ManaCost';
import { Alert, Chip, Paper, Progress } from './Ui';

const examples = ['ask.example.1', 'ask.example.2', 'ask.example.3'];

/** Minutes and seconds since a message was sent, while its reply is written. */
function Elapsed({ since }: { since: string }) {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(timer);
  }, []);
  const seconds = Math.max(0, Math.round((now - Date.parse(since)) / 1000));
  return (
    <span className="muted small">
      {Math.floor(seconds / 60)}:{String(seconds % 60).padStart(2, '0')}
    </span>
  );
}

/**
 * Ask: a conversation with Claude about the deck, kept with it. Asking changes nothing. A reply that comes to a change proposes it,
 * checked as Suggest's changes are, and the player makes each one with its button; changes no longer fit once the deck changed since.
 */
export default function AskPanel({ custom, deck, onOpenEntry }: { custom: CustomDeckDto; deck: DeckDto; onOpenEntry: (entry: EntryDto) => void }) {
  const s = useAppState();
  const t = useT();
  const id = custom.id;
  const chat = s.chats[id];
  const [draft, setDraft] = useState('');
  const [busy, setBusy] = useState(false);
  const box = useRef<HTMLTextAreaElement>(null);

  // Loaded once; again when the conversations were forgotten (signed in or out) while the page stays.
  useEffect(() => {
    if (!chat) void loadChat(id);
  }, [id, chat]);

  if (!chat) return <Progress className="mt-2" />;
  if (!chat.loaded) {
    return (
      <Paper>
        <Alert severity="error" className="mb-2">
          {t('ask.loadfailed', chat.error ?? '')}
        </Alert>
        <button type="button" className="btn btn-outlined" onClick={() => void loadChat(id)}>
          {t('ask.reload')}
        </button>
      </Paper>
    );
  }

  const running = chat.status === 'running';
  const last = chat.messages.at(-1);
  const waiting = last?.role === 'player';
  const ai = s.status?.ai !== false;
  const entries = [...deck.creatures, ...deck.spells, ...deck.lands];

  function send() {
    const text = draft.trim();
    if (text.length === 0 || running) return;
    setDraft('');
    void sendChat(id, text);
  }

  function ask(example: string) {
    setDraft(example);
    box.current?.focus();
  }

  function newConversation() {
    const previous = clearChat(id);
    toast(t('ask.cleared'), 'success', { label: t('undo'), run: () => restoreChat(id, previous) });
  }

  /** Makes one change of a reply, as one save of the deck; Undo puts the deck back as it was. */
  async function make(at: number, index: number) {
    const message = chat.messages[at];
    const change = message.changes?.[index];
    if (!change || !changesFit(message, custom.cards)) return;
    const previous = { cards: custom.cards, plan: custom.plan ?? null };
    const cards = applyChange(custom.cards, change, landsOf(deck, change));
    setBusy(true);
    try {
      await saveCustomDeck(id, { cards, plan: planWithChange(custom.plan, change, cards) });
      setApplied(id, at, index, true);
      const incoming = `${change.copies} ${change.card.name}`;
      const outgoing = change.out.map((c) => `${c.copies} ${c.name}`).join(', ');
      toast(outgoing ? t('improve.swap.done', outgoing, incoming) : t('improve.swap.added', incoming), 'success', {
        label: t('undo'),
        run: () => {
          void saveCustomDeck(id, previous);
          setApplied(id, at, index, false);
        },
      });
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  /** Claude's words: cards of the deck open with their copies and role, a card a change brings in with its own, any other as its image. */
  const rich = (m: ChatMessageDto) =>
    splitCardRefs(m.text).map((part, i) => {
      if (typeof part === 'string') return <Fragment key={i}>{part}</Fragment>;
      if ('mana' in part) return <ManaCost key={i} cost={part.mana} />;
      const change = m.changes?.find((c) => c.card.name === part.card);
      const entry = entries.find((e) => e.name === part.card) ?? (change ? changeEntry(change) : undefined);
      return entry ? (
        <button key={i} type="button" className="card-ref" onClick={() => onOpenEntry(entry)} {...cardPreview(entry.name, entry.imageLarge, entry.imageBack)}>
          {part.card}
        </button>
      ) : (
        <span key={i} className="card-ref" {...cardTap(part.card)}>
          {part.card}
        </span>
      );
    });

  const reply = (m: ChatMessageDto, at: number) => {
    const changes = m.changes ?? [];
    const fits = changesFit(m, custom.cards);
    const open = changes.some((_, i) => !(m.applied ?? []).includes(i));
    return (
      <div key={at} className="chat-msg chat-claude">
        <div className="chat-who">
          <Icon name="sparkle" size={14} /> {t('ask.claude')}
        </div>
        <div className="chat-text">{rich(m)}</div>
        {changes.length > 0 && (
          <div className="chat-changes">
            {changes.map((change, i) => (
              <ChangeLine
                key={i}
                change={change}
                deck={deck}
                made={(m.applied ?? []).includes(i)}
                disabled={busy || !fits}
                action={t('ask.apply')}
                doneText={t('ask.applied')}
                onMake={() => void make(at, i)}
                onOpenEntry={onOpenEntry}
              />
            ))}
            {open && <p className="muted small mt-1">{t(fits ? 'ask.changes.help' : 'ask.stale')}</p>}
          </div>
        )}
        {(m.dropped?.length ?? 0) > 0 && (
          <details className="details mt-1">
            <summary className="muted small">{t('suggest.dropped', m.dropped!.length)}</summary>
            <ul className="small muted">
              {m.dropped!.map((d, i) => (
                <li key={i}>{d}</li>
              ))}
            </ul>
          </details>
        )}
      </div>
    );
  };

  return (
    <Paper className="ask">
      {chat.messages.length === 0 ? (
        <>
          <p className="mb-2">{t('ask.intro')}</p>
          {!hasCollection(s) && !s.analyzing && <p className="muted small mb-2">{t('ask.nocollection')}</p>}
          {ai && (
            <div className="wrap gap-1 mb-1">
              {examples.map((key) => (
                <Chip key={key} outlined className="chat-example" onClick={() => ask(t(key))}>
                  {t(key)}
                </Chip>
              ))}
            </div>
          )}
        </>
      ) : (
        <div className="wrap gap-2 mb-2">
          <p className="muted small grow m-0">{t('ask.short')}</p>
          <button type="button" className="btn btn-text btn-small chat-new" onClick={newConversation}>
            <Icon name="plus" size={16} />
            {t('ask.new')}
          </button>
        </div>
      )}

      <div className="chat">
        {chat.messages.map((m, at) =>
          m.role === 'player' ? (
            <div key={at} className="chat-msg chat-player">
              {m.text}
            </div>
          ) : (
            reply(m, at)
          ),
        )}
        {waiting && running && (
          <div className="chat-msg chat-claude">
            <div className="chat-who">
              <Icon name="sparkle" size={14} /> {t('ask.claude')} <Elapsed since={last.at} />
            </div>
            <Progress className="mb-1" />
            <p className="muted small m-0">{t('ask.thinking')}</p>
          </div>
        )}
      </div>

      {waiting && !running && (
        <div className="mt-2">
          {chat.status === 'limit' ? (
            <Alert severity="warning">{t('ai.limit')}</Alert>
          ) : chat.status === 'unavailable' ? (
            <Alert severity="info">{t('ai.unavailable')}</Alert>
          ) : chat.status === 'signin' ? (
            <Alert severity="info">
              {t('ai.signin')}{' '}
              <button type="button" className="link-btn" onClick={() => void signIn(window.location.pathname + window.location.search)}>
                {t('account.signin')}
              </button>
            </Alert>
          ) : (
            <Alert severity={chat.status === 'idle' ? 'info' : 'error'}>
              {chat.status === 'idle' ? t('ask.unanswered') : t('ask.failed', chat.error ?? '')}{' '}
              <button type="button" className="link-btn" onClick={() => void retryChat(id)}>
                {t('ask.retry')}
              </button>
            </Alert>
          )}
        </div>
      )}

      {ai ? (
        <form
          className="chat-input"
          onSubmit={(e) => {
            e.preventDefault();
            send();
          }}
        >
          <textarea
            ref={box}
            className="textarea"
            rows={2}
            value={draft}
            maxLength={1000}
            placeholder={t('ask.placeholder')}
            aria-label={t('ask.placeholder')}
            onChange={(e) => setDraft(e.target.value)}
            onKeyDown={(e) => {
              // Enter sends, Shift+Enter starts a new line.
              if (e.key === 'Enter' && !e.shiftKey && !e.nativeEvent.isComposing) {
                e.preventDefault();
                send();
              }
            }}
          />
          <button type="submit" className="btn btn-filled" disabled={running || draft.trim().length === 0}>
            {t('ask.send')}
          </button>
        </form>
      ) : (
        <Alert severity="info" className="mt-2">
          {t('ai.unavailable')}
        </Alert>
      )}
    </Paper>
  );
}
