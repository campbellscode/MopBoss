'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import { api, errorText } from '../api';
import { AdminShell } from '../AdminShell';
import { Icon } from '../icons';
import { useSession } from '../session';
import { Notice, cx, s, when } from '../ui';
import { AlertChip, StatusChip, endOfToday } from './shared';

type Dashboard = {
  open: Record<'New' | 'Contacted' | 'Quoted' | 'Scheduled', number>;
  completedLast30Days: number;
  completedTotal: number;
  newCount: number;
  oldestNewAt: string | null;
  followUpsDue: Array<{
    reference: string;
    name: string;
    dueAt: string;
    lastFollowUp: string | null;
  }>;
  alerts: Record<'sent' | 'pending' | 'failed' | 'handled', number>;
  alertsNeedingAttention: string[];
  recent: Array<{ reference: string; what: string; at: string }>;
};

export function DashboardPage() {
  return (
    <AdminShell title="Home">
      <DashboardContent />
    </AdminShell>
  );
}

function greeting() {
  const h = new Date().getHours();
  return h < 12 ? 'Good morning' : h < 17 ? 'Good afternoon' : 'Good evening';
}

function DashboardContent() {
  const { session } = useSession();
  const [data, setData] = useState<Dashboard | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    api<Dashboard>(`/dashboard?dueBefore=${encodeURIComponent(endOfToday())}`)
      .then(setData)
      .catch((e) => setError(errorText(e)));
  }, []);
  const first = session?.user?.name.split(' ')[0] ?? '';
  const today = new Date().toLocaleDateString('en-US', {
    weekday: 'long',
    month: 'long',
    day: 'numeric',
  });

  return (
    <>
      <div className={cx(s.row, s.wrap)} style={{ marginBottom: 20, gap: 16 }}>
        <div className={s.grow}>
          <p className={s.eyebrow}>{today}</p>
          <h1 style={{ marginTop: 6 }}>
            {greeting()}, <span className={s.accent}>{first}</span>
          </h1>
        </div>
        <div className={cx(s.row, s.wrap)}>
          <Link className={s.btn} href="/admin/requests">
            <Icon name="inbox" size={18} /> All requests
          </Link>
          <a className={cx(s.btn, s.primary)} href="/" target="_blank" rel="noopener">
            <Icon name="ext" size={18} /> View website
          </a>
        </div>
      </div>
      {error && <Notice tone="bad">{error}</Notice>}
      {!data && !error && <div className={s.skeleton} />}
      {data && <Body data={data} />}
    </>
  );
}

function Body({ data }: { data: Dashboard }) {
  const failed = data.alerts.failed;
  const due = data.followUpsDue;
  const pipe: Array<[string, number, string]> = [
    ['New', data.open.New, 'New requests'],
    ['Contacted', data.open.Contacted, 'Awaiting follow-up'],
    ['Quoted', data.open.Quoted, 'Price sent'],
    ['Scheduled', data.open.Scheduled, 'Booked jobs'],
    ['Completed', data.completedLast30Days, 'Done in the last 30 days'],
  ];
  return (
    <div className={cx(s.grid, s.gMain)}>
      <div className={s.stack} style={{ ['--gap' as string]: '14px' }}>
        <section className={cx(s.card, s.pad, s.cardInk)} aria-labelledby="today-h">
          <div className={s.cardHead}>
            <h2 id="today-h">Needs you today</h2>
          </div>
          <div className={s.stack} style={{ ['--gap' as string]: '10px' }}>
            <TodayLink
              href="/admin/requests?status=New"
              count={data.newCount}
              title={data.newCount === 1 ? 'New quote request' : 'New quote requests'}
              detail={
                data.oldestNewAt
                  ? `The oldest came in ${when(data.oldestNewAt).toLowerCase()}.`
                  : 'Nothing waiting.'
              }
            />
            <TodayLink
              href={
                due.length === 1
                  ? `/admin/requests/${due[0].reference}`
                  : '/admin/requests?status=Contacted'
              }
              count={due.length}
              title={due.length === 1 ? 'Follow-up due today' : 'Follow-ups due today'}
              detail={
                due.length
                  ? due
                      .map((d) => d.name)
                      .slice(0, 3)
                      .join(', ') + (due[0].lastFollowUp ? ` · ${due[0].lastFollowUp}` : '')
                  : 'None due.'
              }
            />
            <TodayLink
              href="/admin/alerts"
              count={failed}
              title={failed === 1 ? 'Request not emailed to you' : 'Requests not emailed to you'}
              detail={failed ? 'They are safe here. Open them to reply.' : 'All caught up.'}
            />
          </div>
        </section>

        <section aria-labelledby="pipe-h">
          <div className={s.cardHead} style={{ margin: '6px 0 10px' }}>
            <h2 id="pipe-h">Your requests at a glance</h2>
            <Link className={s.small} href="/admin/requests">
              See all
            </Link>
          </div>
          <div className={s.pipe}>
            {pipe.map(([status, n, label]) => (
              <Link key={status} href={`/admin/requests?status=${status}`}>
                <StatusChip status={status} />
                <div className={s.pipeN}>{n}</div>
                <div className={s.pipeL}>{label}</div>
              </Link>
            ))}
          </div>
        </section>

        <section className={cx(s.card, s.pad)} aria-labelledby="act-h">
          <div className={s.cardHead}>
            <h2 id="act-h">Recent activity</h2>
          </div>
          {data.recent.length ? (
            <ul className={s.feed}>
              {data.recent.map((e, i) => (
                <li key={i}>
                  <span className={s.feedDot}>
                    <Icon name="inbox" size={17} />
                  </span>
                  <div className={s.grow}>
                    <Link
                      href={`/admin/requests/${e.reference}`}
                      style={{ color: 'var(--ink)', textDecoration: 'none' }}
                    >
                      {e.what}
                    </Link>
                    <div className={cx(s.tiny, s.muted)}>{when(e.at)}</div>
                  </div>
                </li>
              ))}
            </ul>
          ) : (
            <p className={cx(s.small, s.muted)}>
              No requests yet. They&apos;ll appear here as soon as customers send them.
            </p>
          )}
        </section>
      </div>

      <div className={s.stack} style={{ ['--gap' as string]: '14px' }}>
        <section className={cx(s.card, s.pad)} aria-labelledby="qa-h">
          <div className={s.cardHead}>
            <h2 id="qa-h">Quick actions</h2>
          </div>
          <div className={s.quick}>
            <Link href="/admin/requests">
              <Icon name="inbox" size={22} />
              Find a request
            </Link>
            <Link href="/admin/alerts">
              <Icon name="bell" size={22} />
              Request alerts
            </Link>
            <Link href="/admin/account">
              <Icon name="shield" size={22} />
              Account & security
            </Link>
          </div>
        </section>

        <WebsiteCard />

        <section className={cx(s.card, s.pad)} aria-labelledby="em-h">
          <div className={s.cardHead}>
            <h2 id="em-h">Request alerts</h2>
            <Link className={s.small} href="/admin/alerts">
              Details
            </Link>
          </div>
          <div className={s.stack} style={{ ['--gap' as string]: '8px' }}>
            {(['sent', 'pending', 'failed', 'handled'] as const).map((k) => (
              <div key={k} className={cx(s.row, s.between)}>
                <AlertChip state={k} />
                <b className={s.ink}>{data.alerts[k]}</b>
              </div>
            ))}
          </div>
          <p className={cx(s.tiny, s.muted)} style={{ marginTop: 10 }}>
            Every request is saved the moment it&apos;s sent, even when an email can&apos;t go out.
          </p>
        </section>
      </div>
    </div>
  );
}

type ContentSummary = {
  key: string;
  label: string;
  publishedVersion: number | null;
  publishedAt: string | null;
  hasDraft: boolean;
};

/** Where the website's wording stands: changes waiting to publish and the last publish. */
function WebsiteCard() {
  const { can } = useSession();
  const allowed = can('Content.Edit');
  const [docs, setDocs] = useState<ContentSummary[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    if (!allowed) return;
    api<ContentSummary[]>('/content')
      .then(setDocs)
      .catch((e) => setError(errorText(e)));
  }, [allowed]);
  if (!allowed) return null;
  const drafts = docs?.filter((d) => d.hasDraft) ?? [];
  const last = docs
    ?.map((d) => d.publishedAt)
    .filter((x): x is string => !!x)
    .sort()
    .at(-1);
  return (
    <section className={cx(s.card, s.pad)} aria-labelledby="web-h">
      <div className={s.cardHead}>
        <h2 id="web-h">Your website</h2>
        <Link className={s.small} href="/admin/changes">
          Changes
        </Link>
      </div>
      {error && <Notice tone="bad">{error}</Notice>}
      {!docs && !error && <div className={s.skeleton} />}
      {docs && (
        <>
          {drafts.length > 0 ? (
            <Link
              className={cx(s.row, s.between)}
              href="/admin/changes"
              style={{ textDecoration: 'none', color: 'inherit' }}
            >
              <span className={s.grow}>
                <b className={s.ink}>
                  {drafts.length} {drafts.length === 1 ? 'change' : 'changes'} waiting to publish
                </b>
                <span className={cx(s.tiny, s.muted)} style={{ display: 'block' }}>
                  {drafts.map((d) => d.label).join(', ')}
                </span>
              </span>
              <Icon name="right" />
            </Link>
          ) : (
            <p className={cx(s.small, s.muted)}>Everything you&apos;ve saved is live.</p>
          )}
          <p className={cx(s.tiny, s.muted)} style={{ marginTop: 10 }}>
            {last
              ? `Last published ${when(last).toLowerCase()}.`
              : 'Nothing published yet. The website shows the original wording.'}
          </p>
        </>
      )}
    </section>
  );
}

function TodayLink({
  href,
  count,
  title,
  detail,
}: {
  href: string;
  count: number;
  title: string;
  detail: string;
}) {
  return (
    <Link className={s.todayLink} href={href}>
      <span className={cx(s.todayNum, count === 0 && s.todayZero)}>{count}</span>
      <span className={s.grow}>
        <b>{title}</b>
        <small>{detail}</small>
      </span>
      <Icon name="right" />
    </Link>
  );
}
