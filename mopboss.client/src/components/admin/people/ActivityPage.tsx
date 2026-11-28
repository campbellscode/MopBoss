'use client';

import { useCallback, useEffect, useState } from 'react';
import { api, errorText } from '../api';
import { AdminShell } from '../AdminShell';
import { Icon } from '../icons';
import { useSession } from '../session';
import { Button, Notice, PageHead, cx, s, when } from '../ui';
import { SystemOnly } from './PeoplePage';

type Item = {
  id: number;
  at: string;
  who: string | null;
  action: string;
  what: string;
  target: string | null;
  succeeded: boolean;
  network: string | null;
};
type Page = { items: Item[]; before: number | null };

const AREAS: Array<[string, string]> = [
  ['', 'Everything'],
  ['auth', 'Sign-ins'],
  ['admin', 'People'],
  ['mfa', 'Two-step'],
  ['account', 'Own accounts'],
  ['content', 'Website'],
  ['media', 'Photos'],
  ['alert', 'Request alerts'],
];

/** The whole Command Center activity log (system administrators only). */
export function ActivityPage() {
  const { can } = useSession();
  if (!can('Audit.View')) return <SystemOnly title="Activity log" />;
  return <Activity />;
}

function Activity() {
  const [area, setArea] = useState('');
  const [items, setItems] = useState<Item[] | null>(null);
  const [before, setBefore] = useState<number | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async (filter: string, from: number | null) => {
    setBusy(true);
    try {
      const q = new URLSearchParams();
      if (filter) q.set('area', filter);
      if (from) q.set('before', String(from));
      const page = await api<Page>(`/audit?${q}`);
      setItems((prev) => (from ? [...(prev ?? []), ...page.items] : page.items));
      setBefore(page.before);
      setError(null);
    } catch (e) {
      setError(errorText(e));
    } finally {
      setBusy(false);
    }
  }, []);
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    load(area, null);
  }, [area, load]);

  return (
    <AdminShell title="Activity log">
      <PageHead
        title="Activity log"
        sub="Every sign-in, account change and website change, newest first. Kept for 13 months."
      >
        <label className={s.srOnly} htmlFor="area">
          Show
        </label>
        <select
          id="area"
          className={s.sel}
          value={area}
          onChange={(e) => {
            setItems(null);
            setArea(e.target.value);
          }}
        >
          {AREAS.map(([k, l]) => (
            <option key={k} value={k}>
              {l}
            </option>
          ))}
        </select>
      </PageHead>
      {error && <Notice tone="bad">{error}</Notice>}
      {!items && !error && <div className={s.skeleton} />}
      {items && items.length === 0 && <p className={s.muted}>Nothing here yet.</p>}
      {items && items.length > 0 && (
        <ul className={cx(s.feed, s.card, s.pad)}>
          {items.map((e) => (
            <li key={e.id}>
              <span className={s.feedDot}>
                <Icon name={e.succeeded ? 'check' : 'alert'} size={17} />
              </span>
              <div className={s.grow}>
                {e.what}
                {e.target ? <span className={s.muted}> · {e.target}</span> : null}
                <div className={cx(s.tiny, s.muted)}>
                  {when(e.at)} · {e.who ?? 'Not signed in'}
                  {e.network ? ` · ${e.network}` : ''}
                </div>
              </div>
            </li>
          ))}
        </ul>
      )}
      {before && (
        <div style={{ marginTop: 12 }}>
          <Button busy={busy} onClick={() => load(area, before)}>
            Show older
          </Button>
        </div>
      )}
    </AdminShell>
  );
}
