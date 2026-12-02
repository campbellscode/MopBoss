'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import { api, errorText } from '../api';
import { AdminShell } from '../AdminShell';
import { Icon } from '../icons';
import { Notice, PageHead, cx, s, when } from '../ui';
import { AlertChip, type AlertState } from './shared';

type Alert = {
  reference: string;
  name: string;
  receivedAt: string;
  state: AlertState;
  reason: string | null;
  attempts: number;
  sentAt: string | null;
  nextAttemptAt: string | null;
  handledHow: string | null;
};
const TABS: Array<[string, string]> = [
  ['failed', 'Needs you'],
  ['pending', 'Sending soon'],
  ['sent', 'Emailed'],
  ['handled', 'Handled another way'],
];

export function AlertsPage() {
  return (
    <AdminShell title="Inquiry alerts">
      <AlertsContent />
    </AdminShell>
  );
}

function AlertsContent() {
  const [tab, setTab] = useState('failed');
  const [items, setItems] = useState<Alert[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    let alive = true;
    api<Alert[]>(`/alerts?state=${tab}`)
      .then((r) => alive && (setItems(r), setError(null)))
      .catch((e) => alive && setError(errorText(e)));
    return () => {
      alive = false;
    };
  }, [tab]);

  return (
    <>
      <PageHead
        title="Inquiry alerts"
        sub="Every new inquiry is saved first, then emailed to you. This shows whether each email got through."
      />
      <div className={cx(s.card, s.pad)} style={{ marginBottom: 14 }}>
        <div className={s.explain}>
          <div>
            <Icon name="inbox" />{' '}
            <span>
              <b className={s.ink}>Saved</b>
              <br />
              The inquiry is safe the moment it&apos;s sent.
            </span>
          </div>
          <div>
            <Icon name="clock" />{' '}
            <span>
              <b className={s.ink}>Sending soon</b>
              <br />
              If email is slow, we keep trying for about an hour.
            </span>
          </div>
          <div>
            <Icon name="check" />{' '}
            <span>
              <b className={s.ink}>Emailed</b>
              <br />
              It reached your inbox.
            </span>
          </div>
          <div>
            <Icon name="alert" />{' '}
            <span>
              <b className={s.ink}>Needs you</b>
              <br />
              Email didn&apos;t work. Open it to reply, then retry or mark it handled.
            </span>
          </div>
        </div>
      </div>
      <div className={s.pills} role="tablist" aria-label="Alert status">
        {TABS.map(([k, l]) => (
          <button
            key={k}
            type="button"
            role="tab"
            aria-selected={tab === k}
            onClick={() => (setItems(null), setTab(k))}
          >
            {l}
          </button>
        ))}
      </div>
      <div
        role="tabpanel"
        className={s.stack}
        style={{ ['--gap' as string]: '10px', marginTop: 10 }}
      >
        {error && <Notice tone="bad">{error}</Notice>}
        {!items && !error && <div className={s.skeleton} />}
        {items?.length === 0 && (
          <div className={s.empty}>
            <Icon name="check" size={40} />
            <h3>All clear</h3>
            <p className={cx(s.small, s.muted)}>Nothing here right now.</p>
          </div>
        )}
        {items?.map((a) => (
          <article key={a.reference} className={cx(s.ncard, a.state === 'failed' && s.attention)}>
            <div className={cx(s.row, s.wrap)}>
              <b className={s.ink} style={{ fontSize: 15.5 }}>
                {a.name}
              </b>
              <AlertChip state={a.state} />
              <span className={s.grow} />
              <span className={cx(s.tiny, s.muted)}>
                {a.reference} · {when(a.receivedAt)}
              </span>
            </div>
            {a.state === 'failed' && (
              <>
                <div className={s.why}>{a.reason}</div>
                <p className={cx(s.tiny, s.muted)}>
                  Tried {a.attempts} times. The inquiry is saved and you can reply to the customer
                  now.
                </p>
              </>
            )}
            {a.state === 'pending' && (
              <p className={s.small}>
                Sending {a.nextAttemptAt ? `at ${when(a.nextAttemptAt).toLowerCase()}` : 'soon'}. No
                action needed.
              </p>
            )}
            {a.state === 'sent' && a.sentAt && (
              <p className={cx(s.small, s.muted)}>
                Reached your inbox {when(a.sentAt).toLowerCase()}.
              </p>
            )}
            {a.state === 'handled' && a.handledHow && (
              <p className={cx(s.small, s.muted)}>{a.handledHow}</p>
            )}
            <div>
              <Link
                className={cx(s.btn, s.sm, a.state === 'failed' && s.primary)}
                href={`/admin/requests/${a.reference}`}
              >
                {a.state === 'failed' ? 'Open and fix' : 'Open inquiry'}
              </Link>
            </div>
          </article>
        ))}
      </div>
      <p className={cx(s.tiny, s.muted)} style={{ marginTop: 14 }}>
        &ldquo;Try sending again&rdquo; only ever emails your inquiry-alert address, which is set on
        the server. It can&apos;t send to anyone else.
      </p>
    </>
  );
}
