'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { api, ApiError, errorText } from '../api';

export type Revision<B> = {
  version: number;
  state: string;
  body: B;
  savedAt: string;
  savedBy: string | null;
  publishedAt: string | null;
  publishedBy: string | null;
  basedOnVersion: number | null;
  token: string;
};
export type DocumentView<B> = {
  key: string;
  label: string;
  published: Revision<B> | null;
  draft: Revision<B> | null;
};
export type PublishResult = { version: number; website: 'updated' | 'pending'; message: string };

// ------------------------------------------------------------------ unsaved-changes guard
let dirtyAnywhere = false;
/** Asks before leaving with unsaved changes (used by the menu and by in-editor navigation). */
export function confirmLeave(): boolean {
  return (
    !dirtyAnywhere ||
    window.confirm('You have changes that are not saved. Leave without saving them?')
  );
}

/**
 * One area of website content in the editor: the latest draft (or published) body, saving with
 * the draft token so two tabs can't overwrite each other, publishing, discarding and restoring.
 */
export function useDocument<B>(key: string) {
  const [doc, setDoc] = useState<DocumentView<B> | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [conflict, setConflict] = useState(false);
  const [dirty, setDirtyState] = useState(false);
  const busy = useRef(false);

  const setDirty = useCallback((value: boolean) => {
    dirtyAnywhere = value;
    setDirtyState(value);
  }, []);

  useEffect(() => {
    const warn = (e: BeforeUnloadEvent) => {
      if (dirtyAnywhere) e.preventDefault();
    };
    window.addEventListener('beforeunload', warn);
    return () => {
      window.removeEventListener('beforeunload', warn);
      dirtyAnywhere = false;
    };
  }, []);

  const load = useCallback(async () => {
    try {
      setDoc(await api<DocumentView<B>>(`/content/${key}`));
      setConflict(false);
      setError(null);
      setDirty(false);
    } catch (e) {
      setError(errorText(e));
    }
  }, [key, setDirty]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    load();
  }, [load]);

  const guard = async <T>(fn: () => Promise<T>): Promise<T | null> => {
    if (busy.current) return null;
    busy.current = true;
    try {
      return await fn();
    } catch (e) {
      if (e instanceof ApiError && e.status === 409) setConflict(true);
      throw e;
    } finally {
      busy.current = false;
    }
  };

  const saveDraft = async (body: B) =>
    guard(async () => {
      const next = await api<DocumentView<B>>(`/content/${key}/draft`, {
        method: 'PUT',
        body: { body, token: doc?.draft?.token ?? null },
      });
      setDoc(next);
      setDirty(false);
      return next;
    });

  const publish = async (token: string) =>
    guard(async () => {
      const result = await api<PublishResult>(`/content/${key}/publish`, {
        method: 'POST',
        body: { token },
      });
      await load();
      return result;
    });

  const discard = async () =>
    guard(async () => {
      const next = await api<DocumentView<B>>(`/content/${key}/discard`, {
        method: 'POST',
        body: { token: doc?.draft?.token ?? null },
      });
      setDoc(next);
      setDirty(false);
      return next;
    });

  const restore = async (version: number) =>
    guard(async () => {
      const next = await api<DocumentView<B>>(`/content/${key}/history/${version}/restore`, {
        method: 'POST',
        body: { token: doc?.draft?.token ?? null },
      });
      setDoc(next);
      setDirty(false);
      return next;
    });

  return { doc, error, conflict, dirty, setDirty, load, saveDraft, publish, discard, restore };
}
