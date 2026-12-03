'use client';

import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react';
import { usePathname, useRouter } from 'next/navigation';
import { ApiError, api, onAuthLost, resetCsrf } from './api';
import { s } from './ui';

export type SessionUser = { name: string; email: string; roles: string[]; permissions: string[] };
export type SessionState = {
  /** 'unreachable': the API didn't answer (offline, restarting): not the same as signed out. */
  state: 'signed-out' | 'code-required' | 'mfa-setup' | 'signed-in' | 'unreachable';
  user: SessionUser | null;
  /** For 'unreachable': what the server said (for example, that it isn't set up yet). */
  message?: string;
};

type SessionApi = {
  session: SessionState | null;
  retry: () => void;
  refresh: () => Promise<SessionState>;
  setSession: (s: SessionState) => void;
  signOut: () => Promise<void>;
  can: (permission: string) => boolean;
};
const SessionContext = createContext<SessionApi | null>(null);

/** How long the first session check may take before the Command Center says it can't connect. */
export const SESSION_TIMEOUT_MS = 20_000;

export function SessionProvider({ children }: { children: ReactNode }) {
  const [session, setSessionState] = useState<SessionState | null>(null);
  const router = useRouter();
  const pathname = usePathname();

  const setSession = useCallback((next: SessionState) => {
    resetCsrf(); // tokens are bound to who is signed in
    setSessionState(next);
  }, []);
  const refresh = useCallback(async () => {
    const next = await api<SessionState>('/auth/session');
    setSessionState(next);
    return next;
  }, []);

  const [attempt, setAttempt] = useState(0);
  useEffect(() => {
    let alive = true;
    // Never wait indefinitely: a request that hasn't answered by then shows the error and Try again.
    api<SessionState>('/auth/session', { signal: AbortSignal.timeout(SESSION_TIMEOUT_MS) })
      .then((next) => alive && setSessionState(next))
      .catch((e) => {
        if (!alive) return;
        const down = !(e instanceof ApiError) || e.status === 0 || e.status >= 500;
        const message =
          e instanceof ApiError && e.code === 'admin-unavailable' ? e.detail : undefined;
        setSessionState({ state: down ? 'unreachable' : 'signed-out', user: null, message });
      });
    return () => {
      alive = false;
    };
  }, [attempt]);
  const retry = useCallback(() => {
    setSessionState(null);
    setAttempt((n) => n + 1);
  }, []);

  // The server ended the session (signed out elsewhere, expired): go to sign-in.
  useEffect(
    () =>
      onAuthLost(() => {
        setSession({ state: 'signed-out', user: null });
        router.replace(`/admin/sign-in?next=${encodeURIComponent(pathname)}&expired=1`);
      }),
    [router, pathname, setSession],
  );

  const signOut = useCallback(async () => {
    await api('/auth/sign-out', { method: 'POST', body: {} }).catch(() => undefined);
    setSession({ state: 'signed-out', user: null });
    router.replace('/admin/sign-in?signedOut=1');
  }, [router, setSession]);

  const can = useCallback(
    (p: string) => session?.user?.permissions.includes(p) ?? false,
    [session],
  );
  return (
    <SessionContext.Provider value={{ session, retry, refresh, setSession, signOut, can }}>
      {children}
    </SessionContext.Provider>
  );
}

export function useSession(): SessionApi {
  const value = useContext(SessionContext);
  if (!value) throw new Error('useSession must be used inside SessionProvider');
  return value;
}

/**
 * Shows its children only to a fully signed-in user; otherwise sends the visitor to the right
 * step. This is a convenience for the interface: the API checks every request itself.
 */
export function RequireSignIn({ children }: { children: ReactNode }) {
  const { session, retry } = useSession();
  const router = useRouter();
  const pathname = usePathname();
  useEffect(() => {
    if (!session) return;
    if (session.state === 'mfa-setup') router.replace('/admin/two-step');
    else if (session.state !== 'signed-in' && session.state !== 'unreachable')
      router.replace(`/admin/sign-in?next=${encodeURIComponent(pathname)}`);
  }, [session, router, pathname]);
  if (session?.state === 'unreachable') {
    return (
      <div className={s.auth} role="alert">
        <p>
          {session.message ??
            "The Command Center can't be reached right now. Check your connection, then try again."}
        </p>
        <p>
          <button type="button" className={s.btn} onClick={retry}>
            Try again
          </button>
        </p>
      </div>
    );
  }
  if (session?.state !== 'signed-in') {
    return (
      <div className={s.auth} aria-busy="true">
        <p className={s.muted}>Loading…</p>
      </div>
    );
  }
  return <>{children}</>;
}
