'use client';

import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useCallback, useEffect, useRef, useState } from 'react';
import { api, errorText } from '../api';
import { AdminShell } from '../AdminShell';
import { Icon } from '../icons';
import { Button, Notice, PageHead, cx, s, when } from '../ui';
import {
  AlertChip,
  LIFECYCLE,
  StatusChip,
  endOfToday,
  statusLabel,
  type AlertState,
} from './shared';

type Item = {
  reference: string;
  name: string;
  service: string;
  location: string | null;
  preferredContact: 'Call' | 'Text' | 'Email' | null;
  status: string;
  createdAt: string;
  alert: AlertState;
  followUpDueAt: string | null;
  walkthroughAt: string | null;
  scheduledFor: string | null;
};
type Page = {
  items: Item[];
  total: number;
  page: number;
  pageSize: number;
  statusCounts: Record<string, number>;
  services: string[];
};
type Filters = { q: string; status: string; service: string; days: string; page: number };

const STATUSES = ['All', ...LIFECYCLE, 'Cancelled'];
const RANGES: Array<[string, string]> = [
  ['', 'Any time'],
  ['7', 'Last 7 days'],
  ['30', 'Last 30 days'],
];

function readFilters(): Filters {
  const q = new URLSearchParams(window.location.search);
  return {
    q: q.get('q') ?? '',
    status: q.get('status') ?? 'All',
    service: q.get('service') ?? '',
    days: q.get('days') ?? '',
    page: Number(q.get('page')) || 1,
  };
}

export function RequestsPage() {
  return (
    <AdminShell title="Customer inquiries">
      <RequestsContent />
    </AdminShell>
  );
}

function RequestsContent() {
  const router = useRouter();
  const [filters, setFilters] = useState<Filters | null>(null);
  const [data, setData] = useState<Page | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [text, setText] = useState('');
  const debounce = useRef<ReturnType<typeof setTimeout> | null>(null);

  useEffect(() => {
    const f = readFilters();
    // Filters live in the address bar so links from the dashboard and Back both work.
    /* eslint-disable react-hooks/set-state-in-effect */
    setFilters(f);
    setText(f.q);
    /* eslint-enable react-hooks/set-state-in-effect */
  }, []);

  const load = useCallback(async (f: Filters, signal: AbortSignal) => {
    const params = new URLSearchParams();
    if (f.q) params.set('q', f.q);
    if (f.status !== 'All') params.set('status', f.status);
    if (f.service) params.set('service', f.service);
    if (f.days) params.set('days', f.days);
    if (f.page > 1) params.set('page', String(f.page));
    const qs = params.toString();
    window.history.replaceState(null, '', `/admin/requests${qs ? `?${qs}` : ''}`);
    setLoading(true);
    try {
      setData(await api<Page>(`/requests${qs ? `?${qs}` : ''}`, { signal }));
      setError(null);
    } catch (e) {
      if ((e as Error).name !== 'AbortError') setError(errorText(e));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (!filters) return;
    const ctrl = new AbortController();
    // Fetching is the point of this effect; the loading flag is set as it starts.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    load(filters, ctrl.signal);
    return () => ctrl.abort();
  }, [filters, load]);

  const update = (patch: Partial<Filters>) =>
    setFilters((f) => (f ? { ...f, page: 1, ...patch } : f));
  const onSearch = (value: string) => {
    setText(value);
    if (debounce.current) clearTimeout(debounce.current);
    debounce.current = setTimeout(() => update({ q: value.trim() }), 300);
  };

  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1;
  const total = data ? Object.values(data.statusCounts).reduce((a, b) => a + b, 0) : 0;

  return (
    <>
      <PageHead
        title="Customer inquiries"
        sub="Everyone who got in touch through the website. Newest first."
      />
      <div className={s.toolbar}>
        <div className={s.search}>
          <Icon name="search" size={18} />
          <label className={s.srOnly} htmlFor="req-q">
            Search inquiries
          </label>
          <input
            id="req-q"
            type="search"
            placeholder="Search name, email, phone or MB- number"
            value={text}
            autoComplete="off"
            onChange={(e) => onSearch(e.target.value)}
          />
        </div>
        <label className={s.srOnly} htmlFor="req-svc">
          Service
        </label>
        <select
          id="req-svc"
          className={s.sel}
          value={filters?.service ?? ''}
          onChange={(e) => update({ service: e.target.value })}
        >
          <option value="">All services</option>
          {data?.services.map((sv) => (
            <option key={sv} value={sv}>
              {sv}
            </option>
          ))}
        </select>
        <label className={s.srOnly} htmlFor="req-days">
          Date
        </label>
        <select
          id="req-days"
          className={s.sel}
          value={filters?.days ?? ''}
          onChange={(e) => update({ days: e.target.value })}
        >
          {RANGES.map(([v, l]) => (
            <option key={v} value={v}>
              {l}
            </option>
          ))}
        </select>
      </div>
      <div className={s.pills} role="group" aria-label="Filter by status">
        {STATUSES.map((st) => (
          <button
            key={st}
            type="button"
            aria-pressed={(filters?.status ?? 'All') === st}
            onClick={() => update({ status: st })}
          >
            {st === 'All' ? 'All' : statusLabel(st)}
            <span className={s.pillCount}>
              {st === 'All' ? total : (data?.statusCounts[st] ?? 0)}
            </span>
          </button>
        ))}
      </div>
      <p className={s.srOnly} aria-live="polite">
        {data ? `${data.total} inquiries shown` : ''}
      </p>

      {error && <Notice tone="bad">{error}</Notice>}
      {!data && !error && <div className={s.skeleton} style={{ marginTop: 8 }} />}
      {data && data.items.length === 0 && (
        <div className={s.empty} style={{ marginTop: 8 }}>
          <Icon name="search" size={40} />
          <h3>{total === 0 ? 'No inquiries yet' : 'No inquiries match'}</h3>
          <p className={cx(s.small, s.muted)} style={{ marginTop: 6 }}>
            {total === 0
              ? 'When customers send the contact form, their inquiries appear here.'
              : 'Try a different name, or clear the filters.'}
          </p>
          {total > 0 && (
            <Button
              small
              style={{ marginTop: 12 }}
              onClick={() => (
                setText(''),
                setFilters({ q: '', status: 'All', service: '', days: '', page: 1 })
              )}
            >
              Clear filters
            </Button>
          )}
        </div>
      )}
      {data && data.items.length > 0 && (
        <div style={{ marginTop: 8, opacity: loading ? 0.6 : 1 }} aria-busy={loading}>
          <ul className={s.rlist}>
            {data.items.map((r) => (
              <li key={r.reference}>
                <Link className={s.rcard} href={`/admin/requests/${r.reference}`}>
                  <span className={s.who}>{r.name}</span>
                  <StatusChip status={r.status} />
                  <span className={s.rmeta}>
                    <span>{r.service}</span>
                    <span>{when(r.createdAt)}</span>
                    <span>{r.reference}</span>
                  </span>
                  <Flag item={r} />
                </Link>
              </li>
            ))}
          </ul>
          <table className={s.rtable}>
            <caption className={s.srOnly}>Customer inquiries</caption>
            <thead>
              <tr>
                <th scope="col">Customer</th>
                <th scope="col">Service</th>
                <th scope="col">Received</th>
                <th scope="col">Status</th>
                <th scope="col">Email to you</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((r) => (
                <tr key={r.reference} onClick={() => router.push(`/admin/requests/${r.reference}`)}>
                  <td>
                    <Link className={cx(s.rowLink, s.who)} href={`/admin/requests/${r.reference}`}>
                      {r.name}
                    </Link>
                    <div className={cx(s.tiny, s.muted)}>
                      {r.reference}
                      {isDue(r) && <b style={{ color: 'var(--warn)' }}> · Follow up today</b>}
                    </div>
                  </td>
                  <td>
                    {r.service}
                    <div className={cx(s.tiny, s.muted)}>
                      {[
                        r.location,
                        r.preferredContact && `Prefers ${r.preferredContact.toLowerCase()}`,
                      ]
                        .filter(Boolean)
                        .join(' · ')}
                    </div>
                  </td>
                  <td>{when(r.createdAt)}</td>
                  <td>
                    <StatusChip status={r.status} />
                  </td>
                  <td>
                    <AlertChip state={r.alert} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {pages > 1 && (
            <nav className={s.pager} aria-label="Pages">
              <Button
                small
                icon="left"
                disabled={data.page <= 1}
                onClick={() => setFilters((f) => f && { ...f, page: f.page - 1 })}
              >
                Newer
              </Button>
              <span className={s.small}>
                Page {data.page} of {pages}
              </span>
              <Button
                small
                disabled={data.page >= pages}
                onClick={() => setFilters((f) => f && { ...f, page: f.page + 1 })}
              >
                Older <Icon name="right" size={18} />
              </Button>
            </nav>
          )}
        </div>
      )}
    </>
  );
}

const isDue = (r: Item) =>
  !!r.followUpDueAt &&
  new Date(r.followUpDueAt) <= new Date(endOfToday()) &&
  r.status !== 'Completed' &&
  r.status !== 'Cancelled';

function Flag({ item }: { item: Item }) {
  if (item.alert === 'failed')
    return (
      <span className={s.flag}>
        <Icon name="alert" size={14} /> Not emailed to you
      </span>
    );
  if (item.status === 'WalkthroughScheduled' && item.walkthroughAt)
    return (
      <span className={cx(s.flag, s.flagWarn)}>
        <Icon name="clock" size={14} /> Walkthrough {when(item.walkthroughAt).toLowerCase()}
      </span>
    );
  if (isDue(item))
    return (
      <span className={cx(s.flag, s.flagWarn)}>
        <Icon name="clock" size={14} /> Follow up {when(item.followUpDueAt!, false).toLowerCase()}
      </span>
    );
  return null;
}
