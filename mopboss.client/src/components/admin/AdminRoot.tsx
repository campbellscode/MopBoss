'use client';

import type { ReactNode } from 'react';
import { SessionProvider } from './session';
import { UiProvider, s } from './ui';

/** Wraps every /admin page: styles, the signed-in session, toasts and confirmations. */
export function AdminRoot({ children }: { children: ReactNode }) {
  return (
    <div className={s.app}>
      <SessionProvider>
        <UiProvider>{children}</UiProvider>
      </SessionProvider>
    </div>
  );
}
