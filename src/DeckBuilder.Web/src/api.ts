import type { AnalyzeRequest, AnalyzeResponse, ArenaParseResponse, BuildRequest, DeckDto, StatusDto, UserInfo } from './types';

/** The header the API requires on every POST as its cross-site request forgery guard. */
const xhr = { 'X-Requested-With': 'XMLHttpRequest' };

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    message: string,
  ) {
    super(message);
  }
}

async function problemTitle(response: Response): Promise<string> {
  try {
    const body = (await response.json()) as { title?: string };
    if (body && typeof body.title === 'string') return body.title;
  } catch {
    // not a problem document
  }
  return `${response.status} ${response.statusText}`;
}

async function postJson<T>(path: string, body: unknown): Promise<T> {
  const response = await fetch(path, {
    method: 'POST',
    headers: { ...xhr, 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
    credentials: 'same-origin',
  });
  if (!response.ok) throw new ApiError(response.status, await problemTitle(response));
  return (await response.json()) as T;
}

export async function getStatus(): Promise<StatusDto | null> {
  try {
    const response = await fetch('/api/status', { cache: 'no-store', credentials: 'same-origin' });
    if (!response.ok) return null;
    return (await response.json()) as StatusDto;
  } catch {
    return null;
  }
}

export async function getMe(): Promise<UserInfo | null> {
  try {
    const response = await fetch('/api/me', { cache: 'no-store', credentials: 'same-origin' });
    if (!response.ok) return null;
    return (await response.json()) as UserInfo;
  } catch {
    return null;
  }
}

export function analyze(request: AnalyzeRequest): Promise<AnalyzeResponse> {
  return postJson<AnalyzeResponse>('/api/decks/analyze', request);
}

/** Null when the deck cannot be built (the unit is unknown or fails its gate). */
export async function buildDeck(request: BuildRequest): Promise<DeckDto | null> {
  try {
    return await postJson<DeckDto>('/api/decks/build', request);
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return null;
    throw e;
  }
}

/** Streams Player.log files to the API; only the compact JSON comes back. */
export async function parseArenaLogs(files: File[]): Promise<ArenaParseResponse> {
  const form = new FormData();
  for (const file of files) form.append('files', file, file.name);
  const response = await fetch('/api/arena/parse', { method: 'POST', headers: xhr, body: form, credentials: 'same-origin' });
  if (!response.ok) throw new ApiError(response.status, await problemTitle(response));
  return (await response.json()) as ArenaParseResponse;
}

export async function logout(): Promise<void> {
  try {
    await fetch('/auth/logout', { method: 'POST', headers: xhr, credentials: 'same-origin' });
  } catch {
    // the cookie may already be gone; the client forgets the user either way
  }
}

export function loginUrl(provider: string, returnUrl: string): string {
  return `/auth/login/${encodeURIComponent(provider)}?returnUrl=${encodeURIComponent(returnUrl)}`;
}
