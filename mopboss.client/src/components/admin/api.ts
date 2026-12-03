/**
 * Command Center API client. Same origin only (/api/admin/...), cookies sent automatically
 * (HttpOnly, never readable here), and every change carries the antiforgery token in a
 * header. Nothing is stored in localStorage or sessionStorage.
 */

export class ApiError extends Error {
  constructor(
    public status: number,
    public detail: string,
    public code?: string,
    public retryAfterSeconds?: number,
  ) {
    super(detail);
  }
}

let csrfToken: string | null = null;

/** The antiforgery token is tied to who is signed in; drop it whenever that changes. */
export function resetCsrf(): void {
  csrfToken = null;
}

async function csrf(refresh = false): Promise<string> {
  if (!csrfToken || refresh) {
    const res = await fetch('/api/admin/antiforgery', {
      credentials: 'same-origin',
      cache: 'no-store',
    });
    if (!res.ok) {
      const problem = (await res.json().catch(() => null)) as {
        detail?: string;
        code?: string;
      } | null;
      throw new ApiError(
        res.status,
        problem?.detail ?? 'The Command Center is not reachable right now.',
        problem?.code,
      );
    }
    csrfToken = ((await res.json()) as { token: string }).token;
  }
  return csrfToken;
}

type Listener = (status: number) => void;
const authListeners = new Set<Listener>();
/** Lets the session provider react when the server says the session has ended. */
export function onAuthLost(listener: Listener): () => void {
  authListeners.add(listener);
  return () => authListeners.delete(listener);
}

const FRIENDLY: Record<number, string> = {
  401: 'You have been signed out. Please sign in again.',
  403: "You don't have permission to do that.",
  404: "That couldn't be found. It may have been removed.",
  409: 'Someone changed this while you were editing. Reload to see the latest, then try again.',
  413: 'That file is too large.',
  429: 'Too many tries. Wait a few minutes, then try again.',
};

export async function api<T>(
  path: string,
  options: {
    method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
    body?: unknown;
    form?: FormData;
    signal?: AbortSignal;
  } = {},
): Promise<T> {
  const method = options.method ?? 'GET';
  const send = async (token?: string) => {
    const headers: Record<string, string> = { Accept: 'application/json' };
    if (token) headers['X-MB-CSRF'] = token;
    if (options.body !== undefined) headers['Content-Type'] = 'application/json';
    return fetch(`/api/admin${path}`, {
      method,
      headers,
      body: options.form ?? (options.body === undefined ? undefined : JSON.stringify(options.body)),
      credentials: 'same-origin',
      cache: 'no-store',
      signal: options.signal,
    });
  };

  let res: Response;
  try {
    res = await send(method === 'GET' ? undefined : await csrf());
    if (res.status === 400 && method !== 'GET') {
      const problem = (await res
        .clone()
        .json()
        .catch(() => null)) as { code?: string } | null;
      if (problem?.code === 'csrf') res = await send(await csrf(true)); // token expired: refresh once
    }
  } catch (e) {
    if (e instanceof ApiError) throw e;
    if ((e as Error).name === 'AbortError') throw e;
    throw new ApiError(
      0,
      "Couldn't reach the Command Center. Check your connection and try again.",
    );
  }

  if (res.status === 401 && !path.startsWith('/auth/')) authListeners.forEach((l) => l(401));
  if (!res.ok) {
    const problem = (await res.json().catch(() => null)) as {
      detail?: string;
      code?: string;
      errors?: Record<string, string[]>;
    } | null;
    const fieldError = problem?.errors ? Object.values(problem.errors).flat()[0] : undefined;
    const retry = Number(res.headers.get('Retry-After')) || undefined;
    throw new ApiError(
      res.status,
      problem?.detail ??
        fieldError ??
        FRIENDLY[res.status] ??
        'Something went wrong. Please try again.',
      problem?.code,
      retry,
    );
  }
  if (res.status === 204) return undefined as T;
  return (await res.json()) as T;
}

export const errorText = (e: unknown): string =>
  e instanceof ApiError ? e.detail : 'Something went wrong. Please try again.';
