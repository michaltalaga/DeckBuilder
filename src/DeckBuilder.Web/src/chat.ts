import * as api from './api';
import { toast } from './actions';
import { deckSource, waitForJob } from './deckTools';
import * as storage from './storage';
import { getState, setState, type Chat } from './store';
import type { ChatMessageDto, ChatReplyDto } from './types';

// Ask: conversations about a deck, kept where the deck is (on the server for a user, on this device otherwise). The player's message is
// kept at once, with the deck it asks about and then the job writing its reply, so a reload waits for that reply instead of asking again.

/** The reply being waited for, by deck: a newer question, or a new conversation, leaves an older wait behind. */
const runs = new Map<string, number>();
/** The saves of each conversation, one after the other, each of the conversation as it is when its turn comes. */
const saves = new Map<string, Promise<void>>();
const loading = new Set<string>();

/** Changes a conversation; one forgotten meanwhile (signed in or out, the deck deleted) stays forgotten unless it is being loaded. */
function setChat(id: string, patch: Partial<Chat>): void {
  const current = getState().chats[id];
  if (!current && patch.loaded === undefined) return;
  setState({ chats: { ...getState().chats, [id]: { ...(current ?? { messages: [], status: 'idle', error: null, loaded: false }), ...patch } } });
}

function nextRun(id: string): number {
  const run = (runs.get(id) ?? 0) + 1;
  runs.set(id, run);
  return run;
}

/** The conversation about a deck, loaded once; when its last message was still waiting for its reply, the wait goes on. */
export async function loadChat(id: string): Promise<void> {
  const known = getState().chats[id];
  if ((known && known.loaded) || loading.has(id)) return;
  loading.add(id);
  try {
    const messages = getState().user ? await api.getDeckChat(id) : ((await storage.getJson<ChatMessageDto[]>(storage.chatKey(id))) ?? []);
    setChat(id, { messages, status: 'idle', error: null, loaded: true });
    const last = messages.at(-1);
    if (last?.role === 'player' && last.job) {
      setChat(id, { status: 'running' });
      await wait(id, last.job, nextRun(id));
    }
  } catch (e) {
    // Not loaded: nothing may be sent, so the conversation kept is never replaced by an empty one.
    setChat(id, { messages: [], status: 'error', error: e instanceof Error ? e.message : String(e), loaded: false });
  } finally {
    loading.delete(id);
  }
}

/** Keeps the conversation as it is now, after the saves before it. */
function save(id: string): Promise<void> {
  const next = (saves.get(id) ?? Promise.resolve())
    .then(async () => {
      const chat = getState().chats[id];
      if (!chat?.loaded || !getState().custom?.[id]) return;
      if (getState().user) await api.saveDeckChat(id, chat.messages);
      else if (chat.messages.length > 0) await storage.setJson(storage.chatKey(id), chat.messages);
      else await storage.remove(storage.chatKey(id));
    })
    .catch((e: unknown) => toast(e instanceof Error ? e.message : String(e), 'error'));
  saves.set(id, next);
  return next;
}

/** The player's message: kept at once, then Claude's reply when it is written. */
export async function sendChat(id: string, text: string): Promise<void> {
  const chat = getState().chats[id];
  const message = text.trim();
  if (!chat?.loaded || chat.status === 'running' || message.length === 0) return;
  setChat(id, { messages: [...chat.messages, { role: 'player', text: message, at: new Date().toISOString() }] });
  await ask(id);
}

/** Asks again for the reply to the last message: after it failed, or when it never came. */
export function retryChat(id: string): Promise<void> {
  return ask(id);
}

async function ask(id: string): Promise<void> {
  const s = getState();
  const deck = s.custom?.[id];
  const chat = s.chats[id];
  const last = chat?.messages.at(-1);
  if (!deck || !chat?.loaded || last?.role !== 'player') return;
  const run = nextRun(id);
  // The deck the message asks about goes with it: the reply's changes are checked against it.
  setChat(id, { messages: replaceLast(chat.messages, { ...last, deck: deck.cards, job: null }), status: 'running', error: null });
  void save(id);
  try {
    const response = await api.deckChat({
      ...deckSource(s.source),
      format: deck.format ?? s.format,
      lang: s.lang,
      colors: deck.colors,
      cards: deck.cards,
      pinned: deck.pinned,
      plan: deck.plan ?? null,
      conversation: chat.messages.slice(0, -1).map(sent),
      message: last.text,
    });
    if (runs.get(id) !== run) return;
    if (response.status === 'ready' && response.reply) {
      await reply(id, response.reply);
      return;
    }
    if (response.status !== 'running' || !response.jobId) {
      setChat(id, { status: response.status, error: response.error ?? null });
      return;
    }
    const waiting = getState().chats[id]?.messages;
    if (!waiting?.length) return;
    setChat(id, { messages: replaceLast(waiting, { ...waiting[waiting.length - 1], job: response.jobId }) });
    void save(id);
    await wait(id, response.jobId, run);
  } catch (e) {
    if (runs.get(id) === run) setChat(id, { status: 'error', error: e instanceof Error ? e.message : String(e) });
  }
}

/** Waits for the job writing the reply to the last message; when it failed or the server forgot it, the message waits to be asked again. */
async function wait(id: string, job: string, run: number): Promise<void> {
  try {
    const result = await waitForJob(job, () => runs.get(id) !== run);
    if (runs.get(id) !== run) return;
    if (result?.status === 'done' && result.chat) {
      await reply(id, result.chat);
      return;
    }
    const messages = getState().chats[id]?.messages;
    if (!messages?.length) return;
    setChat(id, { messages: replaceLast(messages, { ...messages[messages.length - 1], job: null }), status: 'failed', error: result?.error ?? null });
    void save(id);
  } catch (e) {
    if (runs.get(id) === run) setChat(id, { status: 'error', error: e instanceof Error ? e.message : String(e) });
  }
}

/** Claude's reply after the player's message, checked against the deck that message asked about. */
function reply(id: string, answer: ChatReplyDto): Promise<void> {
  const messages = getState().chats[id]?.messages;
  if (messages?.at(-1)?.role !== 'player') return Promise.resolve();
  const { role, text, at, deck } = messages[messages.length - 1];
  const claude: ChatMessageDto = {
    role: 'claude',
    text: answer.text,
    at: answer.createdAt,
    changes: answer.changes,
    free: answer.free,
    dropped: answer.dropped,
    deck: deck ?? null,
    applied: [],
  };
  setChat(id, { messages: [...replaceLast(messages, { role, text, at }), claude], status: 'idle', error: null });
  return save(id);
}

/** Starts a new conversation about the deck, leaving a reply being waited for behind; returns the old one, for Undo. */
export function clearChat(id: string): ChatMessageDto[] {
  const previous = getState().chats[id]?.messages ?? [];
  nextRun(id);
  setChat(id, { messages: [], status: 'idle', error: null });
  void save(id);
  return previous;
}

/** Brings a conversation back (Undo of a new one). */
export function restoreChat(id: string, messages: ChatMessageDto[]): void {
  nextRun(id);
  setChat(id, { messages, status: 'idle', error: null });
  void save(id);
}

/** Marks a change of one of Claude's replies as made, or not after Undo, and keeps the conversation. */
export function setApplied(id: string, at: number, index: number, made: boolean): void {
  const chat = getState().chats[id];
  const message = chat?.messages[at];
  if (!chat || message?.role !== 'claude') return;
  const applied = (message.applied ?? []).filter((i) => i !== index);
  if (made) applied.push(index);
  setChat(id, { messages: chat.messages.map((m, i) => (i === at ? { ...m, applied } : m)) });
  void save(id);
}

/** A message as the server reads the conversation: who wrote what, the changes proposed and the ones made. */
function sent(m: ChatMessageDto): ChatMessageDto {
  return { role: m.role, text: m.text, at: m.at, changes: m.changes ?? null, applied: m.applied ?? null };
}

function replaceLast(messages: ChatMessageDto[], last: ChatMessageDto): ChatMessageDto[] {
  return [...messages.slice(0, -1), last];
}
