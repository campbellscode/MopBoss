'use client';

import { useEffect, useState } from 'react';
import { api, errorText } from '../api';
import { AdminShell } from '../AdminShell';
import { Icon } from '../icons';
import { Button, Notice, PageHead, cx, s, useUi, when } from '../ui';

type Item = {
  reference: string;
  name: string;
  location: string;
  availability: string;
  status: string;
  createdAt: string;
};
type Detail = {
  reference: string;
  status: string;
  createdAt: string;
  deleteAfter: string;
  name: string;
  phone: string;
  email: string | null;
  preferredContact: 'Call' | 'Text' | 'Email';
  location: string;
  availability: string;
  experience: string;
  hasTransportation: boolean;
  about: string;
  emailState: 'sent' | 'pending' | 'failed' | 'suppressed' | 'handled';
  emailedAt: string | null;
};

export const APPLICATION_STATUS: Array<[string, string]> = [
  ['New', 'New'],
  ['Contacted', 'Contacted'],
  ['Hired', 'Hired'],
  ['NotAFit', 'Not a fit'],
];
const statusLabel = (status: string) =>
  APPLICATION_STATUS.find(([k]) => k === status)?.[1] ?? status;
const EMAIL_NOTE: Record<Detail['emailState'], string> = {
  sent: 'Emailed to you',
  pending: 'Email on its way',
  failed: "Couldn't be emailed to you; it's all here",
  suppressed: 'Not emailed (test setup)',
  handled: 'Not emailed',
};

export function ApplicationsPage() {
  return (
    <AdminShell title="Job applications">
      <ApplicationsContent />
    </AdminShell>
  );
}

function ApplicationsContent() {
  const [items, setItems] = useState<Item[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [open, setOpen] = useState<string | null>(null);

  useEffect(() => {
    let alive = true;
    api<Item[]>('/applications')
      .then((r) => alive && (setItems(r), setError(null)))
      .catch((e) => alive && setError(errorText(e)));
    return () => {
      alive = false;
    };
  }, []);

  const update = (reference: string, change: Partial<Item> | null) =>
    setItems((list) =>
      change === null
        ? (list ?? []).filter((i) => i.reference !== reference)
        : (list ?? []).map((i) => (i.reference === reference ? { ...i, ...change } : i)),
    );

  return (
    <>
      <PageHead
        title="Job applications"
        sub="People who applied through the website's Work with us page, newest first. Each one is deleted automatically six months after it arrives."
      />
      <div className={s.stack} style={{ ['--gap' as string]: '10px' }}>
        {error && <Notice tone="bad">{error}</Notice>}
        {!items && !error && <div className={s.skeleton} />}
        {items?.length === 0 && (
          <div className={s.empty}>
            <Icon name="note" size={40} />
            <h3>No applications yet</h3>
            <p className={cx(s.small, s.muted)}>
              When someone applies on the website, you&apos;ll get an email and it will show here.
            </p>
          </div>
        )}
        {items?.map((a) => (
          <article key={a.reference} className={cx(s.ncard, a.status === 'New' && s.attention)}>
            <div className={cx(s.row, s.wrap)}>
              <b className={s.ink} style={{ fontSize: 15.5 }}>
                {a.name}
              </b>
              <span className={s.chip}>{statusLabel(a.status)}</span>
              <span className={s.grow} />
              <span className={cx(s.tiny, s.muted)}>
                {a.reference} · {when(a.createdAt)}
              </span>
            </div>
            <p className={cx(s.small, s.muted)}>
              {a.availability} · {a.location}
            </p>
            {open === a.reference ? (
              <ApplicationDetail
                reference={a.reference}
                onClose={() => setOpen(null)}
                onChange={(change) => update(a.reference, change)}
              />
            ) : (
              <div>
                <Button small onClick={() => setOpen(a.reference)}>
                  Open application
                </Button>
              </div>
            )}
          </article>
        ))}
      </div>
    </>
  );
}

function ApplicationDetail({
  reference,
  onClose,
  onChange,
}: {
  reference: string;
  onClose: () => void;
  onChange: (change: Partial<Item> | null) => void;
}) {
  const ui = useUi();
  const [d, setD] = useState<Detail | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let alive = true;
    api<Detail>(`/applications/${reference}`)
      .then((r) => alive && setD(r))
      .catch((e) => alive && setError(errorText(e)));
    return () => {
      alive = false;
    };
  }, [reference]);

  const setStatus = async (status: string) => {
    setBusy(true);
    try {
      const next = await api<Detail>(`/applications/${reference}/status`, {
        method: 'POST',
        body: { status },
      });
      setD(next);
      onChange({ status: next.status });
      ui.toast(`Marked ${statusLabel(next.status).toLowerCase()}`);
    } catch (e) {
      ui.toast(errorText(e), 'alert', true);
    } finally {
      setBusy(false);
    }
  };

  const remove = async () => {
    const ok = await ui.confirm({
      title: 'Delete this application?',
      body: 'It is removed for good. Do this if the applicant asks, or once you have decided.',
      confirm: 'Delete',
      danger: true,
    });
    if (!ok) return;
    setBusy(true);
    try {
      await api(`/applications/${reference}`, { method: 'DELETE' });
      ui.toast('Application deleted');
      onChange(null);
    } catch (e) {
      ui.toast(errorText(e), 'alert', true);
      setBusy(false);
    }
  };

  if (error) return <Notice tone="bad">{error}</Notice>;
  if (!d) return <div className={s.skeleton} />;
  const reach =
    d.preferredContact === 'Email' ? `Email ${d.email}` : `${d.preferredContact} ${d.phone}`;

  return (
    <div className={s.stack} style={{ ['--gap' as string]: '10px' }}>
      <dl className={s.dl}>
        <div>
          <dt>Best way to reach them</dt>
          <dd>
            {d.preferredContact === 'Email' && d.email ? (
              <a href={`mailto:${d.email}`}>{reach}</a>
            ) : (
              <a href={`tel:${d.phone.replace(/[^\d+]/g, '')}`}>{reach}</a>
            )}
          </dd>
        </div>
        <div>
          <dt>Phone</dt>
          <dd>{d.phone}</dd>
        </div>
        <div>
          <dt>Email</dt>
          <dd>{d.email ?? 'Not given'}</dd>
        </div>
        <div>
          <dt>City or ZIP</dt>
          <dd>{d.location}</dd>
        </div>
        <div>
          <dt>Looking for</dt>
          <dd>{d.availability}</dd>
        </div>
        <div>
          <dt>Experience</dt>
          <dd>{d.experience}</dd>
        </div>
        <div>
          <dt>Reliable transportation</dt>
          <dd>{d.hasTransportation ? 'Yes' : 'No'}</dd>
        </div>
        <div>
          <dt>About them</dt>
          <dd style={{ fontWeight: 400, whiteSpace: 'pre-wrap' }}>{d.about}</dd>
        </div>
      </dl>
      <p className={cx(s.tiny, s.muted)}>
        {EMAIL_NOTE[d.emailState]}
        {d.emailedAt ? ` ${when(d.emailedAt).toLowerCase()}` : ''}. Deleted automatically{' '}
        {when(d.deleteAfter, false).toLowerCase()}.
      </p>
      <div className={s.pills} role="group" aria-label="Application status">
        {APPLICATION_STATUS.map(([k, l]) => (
          <button
            key={k}
            type="button"
            aria-pressed={d.status === k}
            disabled={busy}
            onClick={() => d.status !== k && setStatus(k)}
          >
            {l}
          </button>
        ))}
      </div>
      <div className={cx(s.row, s.wrap)}>
        <Button small onClick={onClose}>
          Close
        </Button>
        <span className={s.grow} />
        <Button small variant="danger" icon="x" busy={busy} onClick={remove}>
          Delete
        </Button>
      </div>
    </div>
  );
}
