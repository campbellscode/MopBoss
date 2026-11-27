'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { api, ApiError, errorText } from '../api';
import { AdminShell } from '../AdminShell';
import { Icon } from '../icons';
import { useSession } from '../session';
import { Button, Field, Notice, Sheet, cx, s, useUi, when } from '../ui';
import {
  AlertChip,
  LIFECYCLE,
  STATUS_HELP,
  StatusChip,
  money,
  type AlertState,
  type Status,
} from './shared';

type Activity = {
  id: string;
  kind: string;
  what: string;
  text: string | null;
  who: string;
  at: string;
};
type Detail = {
  reference: string;
  status: Status;
  createdAt: string;
  updatedAt: string;
  service: string;
  property: string;
  bedrooms: number;
  bathrooms: number;
  squareFeet: string;
  frequency: string;
  name: string;
  phone: string | null;
  email: string | null;
  zip: string | null;
  message: string | null;
  quotedPrice: number | null;
  scheduledFor: string | null;
  followUpDueAt: string | null;
  cancelReason: string | null;
  alert: {
    state: AlertState;
    reason: string | null;
    attempts: number;
    sentAt: string | null;
    nextAttemptAt: string | null;
    canRetry: boolean;
    canMarkHandled: boolean;
  };
  activity: Activity[];
  version: string;
};

const METHODS = ['Called', 'Texted', 'Emailed', 'Visited', 'Other'];
const OUTCOMES = [
  'Spoke with them',
  'Left a voicemail',
  'No answer',
  'Sent a price',
  "They're thinking it over",
  'Booked the job',
  'Other',
];
const REMINDERS: Array<[string, string]> = [
  ['', 'No reminder'],
  ['1', 'Tomorrow'],
  ['3', 'In 3 days'],
  ['7', 'Next week'],
  ['pick', 'Pick a date'],
];
const CANCEL_REASONS = [
  'Customer changed their mind',
  'Found another option',
  'Outside my area',
  "Couldn't reach them",
  'Other',
];

const digits = (v: string | null) => (v ?? '').replace(/[^\d+]/g, '');
/** 9:00 in the morning, local time, N days from now. */
const morningIn = (days: number) => {
  const d = new Date();
  d.setDate(d.getDate() + days);
  d.setHours(9, 0, 0, 0);
  return d.toISOString();
};

export function RequestDetailPage() {
  return (
    <AdminShell title="Quote request">
      <DetailContent />
    </AdminShell>
  );
}

function DetailContent() {
  const { reference } = useParams<{ reference: string }>();
  const { can } = useSession();
  const { toast } = useUi();
  const [r, setR] = useState<Detail | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [stale, setStale] = useState(false);
  const [asking, setAsking] = useState<Status | null>(null);
  const [handling, setHandling] = useState(false);

  const load = useCallback(async () => {
    try {
      setR(await api<Detail>(`/requests/${encodeURIComponent(reference)}`));
      setStale(false);
      setError(null);
    } catch (e) {
      setError(errorText(e));
    }
  }, [reference]);
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    load();
  }, [load]);

  /** Runs a change; a 409 means someone else changed it first, so offer a reload instead. */
  const change = async (
    path: string,
    body: object | undefined,
    done: string,
    icon: Parameters<typeof toast>[1] = 'check',
  ) => {
    try {
      setR(
        await api<Detail>(`/requests/${encodeURIComponent(reference)}${path}`, {
          method: 'POST',
          body: body ?? {},
        }),
      );
      toast(done, icon);
      return true;
    } catch (e) {
      if (
        e instanceof ApiError &&
        e.status === 409 &&
        path !== '/alert/retry' &&
        path !== '/alert/handled'
      )
        setStale(true);
      toast(errorText(e), 'alert', true);
      return false;
    }
  };

  if (error)
    return (
      <>
        <Link className={s.back} href="/admin/requests">
          <Icon name="left" size={18} /> All requests
        </Link>
        <Notice tone="bad">{error}</Notice>
      </>
    );
  if (!r) return <div className={s.skeleton} />;
  const canEdit = can('Requests.Edit');
  const idx = LIFECYCLE.indexOf(r.status);
  const subject = encodeURIComponent(`Your Mop Boss quote (${r.reference})`);

  const alertCard = (
    <section
      className={cx(s.card, s.pad, r.alert.state === 'failed' && s.attention)}
      aria-labelledby="al-h"
    >
      <div className={s.cardHead}>
        <h3 id="al-h">Email to you</h3>
        <AlertChip state={r.alert.state} />
      </div>
      {r.alert.state === 'sent' && (
        <p className={s.small}>
          This request reached your inbox {r.alert.sentAt ? when(r.alert.sentAt).toLowerCase() : ''}
          .
        </p>
      )}
      {r.alert.state === 'pending' && (
        <p className={s.small}>
          Sending{' '}
          {r.alert.nextAttemptAt ? `at ${when(r.alert.nextAttemptAt).toLowerCase()}` : 'soon'}.
          Nothing to do.
        </p>
      )}
      {r.alert.state === 'handled' && (
        <p className={s.small}>Marked as handled another way, so it won&apos;t be emailed.</p>
      )}
      {r.alert.state === 'suppressed' && (
        <p className={s.small}>Test system: emails are switched off here.</p>
      )}
      {r.alert.state === 'failed' && (
        <>
          <div className={s.why}>{r.alert.reason}</div>
          <p className={cx(s.tiny, s.muted)} style={{ margin: '8px 0 12px' }}>
            Tried {r.alert.attempts} times. The request itself is safe here, and you can reply to
            the customer now.
          </p>
          {can('Alerts.Resolve') && (
            <div className={cx(s.row, s.wrap)}>
              <Button
                small
                variant="primary"
                icon="refresh"
                onClick={() =>
                  change(
                    '/alert/retry',
                    undefined,
                    'Sending again to your request-alert address.',
                    'refresh',
                  )
                }
              >
                Try sending again
              </Button>
              <Button small onClick={() => setHandling(true)}>
                I handled it another way
              </Button>
            </div>
          )}
        </>
      )}
    </section>
  );

  return (
    <>
      <Link className={s.back} href="/admin/requests">
        <Icon name="left" size={18} /> All requests
      </Link>
      <div className={s.pageHead} style={{ marginBottom: 14 }}>
        <div>
          <div className={cx(s.row, s.wrap)}>
            <h1>{r.name}</h1>
            <StatusChip status={r.status} />
          </div>
          <p>
            {r.reference} · received {when(r.createdAt).toLowerCase()}
          </p>
        </div>
      </div>
      {stale && (
        <div style={{ marginBottom: 14 }}>
          <Notice tone="warn">
            Someone changed this request while you were looking at it.{' '}
            <button type="button" className={s.linkBtn} onClick={load}>
              Reload the latest
            </button>
          </Notice>
        </div>
      )}

      <div className={cx(s.grid, s.gMain)}>
        <div className={s.stack} style={{ ['--gap' as string]: '14px' }}>
          <div className={s.contactBar} aria-label={`Contact ${r.name}`}>
            {r.phone ? (
              <a href={`tel:${digits(r.phone)}`}>
                <Icon name="phone" size={22} /> Call
              </a>
            ) : (
              <span aria-disabled="true">
                <Icon name="phone" size={22} /> No phone
              </span>
            )}
            {r.phone ? (
              <a href={`sms:${digits(r.phone)}`}>
                <Icon name="text" size={22} /> Text
              </a>
            ) : (
              <span aria-disabled="true">
                <Icon name="text" size={22} /> Text
              </span>
            )}
            {r.email ? (
              <a href={`mailto:${r.email}?subject=${subject}`}>
                <Icon name="mail" size={22} /> Email
              </a>
            ) : (
              <span aria-disabled="true">
                <Icon name="mail" size={22} /> No email
              </span>
            )}
          </div>

          <section className={cx(s.card, s.pad)} aria-labelledby="st-h">
            <div className={s.cardHead}>
              <h3 id="st-h">Where this request stands</h3>
              {canEdit && r.status !== 'Cancelled' && (
                <button
                  type="button"
                  className={cx(s.linkBtn, s.small)}
                  onClick={() => setAsking('Cancelled')}
                >
                  Cancel request
                </button>
              )}
            </div>
            {r.status === 'Cancelled' ? (
              <Notice tone="info" icon="x">
                Cancelled: {r.cancelReason ?? 'no reason given'}.{' '}
                {canEdit && (
                  <button type="button" className={s.linkBtn} onClick={() => setAsking('New')}>
                    Reopen
                  </button>
                )}
              </Notice>
            ) : (
              <div className={s.steps} role="group" aria-label="Status">
                {LIFECYCLE.map((st, i) => {
                  const state = i < idx ? s.stepDone : i === idx ? s.stepNow : '';
                  return (
                    <button
                      key={st}
                      type="button"
                      className={state}
                      disabled={!canEdit}
                      aria-current={i === idx ? 'step' : undefined}
                      aria-label={`${st}${i < idx ? ' (done)' : i === idx ? ' (current)' : ''}`}
                      onClick={() => st !== r.status && setAsking(st)}
                    >
                      <span className={s.pip}>{i < idx && <Icon name="check" size={14} />}</span>
                      {st}
                    </button>
                  );
                })}
              </div>
            )}
            <p className={cx(s.small, s.muted)}>
              {STATUS_HELP[r.status]}
              {r.status === 'Scheduled' && r.scheduledFor && (
                <>
                  {' '}
                  · <b className={s.ink}>{when(r.scheduledFor)}</b>
                </>
              )}
              {r.followUpDueAt && r.status !== 'Completed' && r.status !== 'Cancelled' && (
                <>
                  {' '}
                  · Follow up <b className={s.ink}>{when(r.followUpDueAt, false).toLowerCase()}</b>
                </>
              )}
            </p>
          </section>

          <section className={cx(s.card, s.pad)} aria-labelledby="d-h">
            <div className={s.cardHead}>
              <h3 id="d-h">What they asked for</h3>
            </div>
            <dl className={s.dl}>
              <div>
                <dt>Service</dt>
                <dd>{r.service}</dd>
              </div>
              <div>
                <dt>Home</dt>
                <dd>
                  {r.property} · {r.bedrooms} bed · {r.bathrooms} bath · {r.squareFeet} sq ft
                </dd>
              </div>
              <div>
                <dt>How often</dt>
                <dd>{r.frequency}</dd>
              </div>
              <div>
                <dt>ZIP code</dt>
                <dd>{r.zip ?? 'Not given'}</dd>
              </div>
              <div>
                <dt>Phone</dt>
                <dd>{r.phone ?? 'Not given'}</dd>
              </div>
              <div>
                <dt>Email</dt>
                <dd>{r.email ?? 'Not given'}</dd>
              </div>
              <div>
                <dt>Their message</dt>
                <dd style={{ fontWeight: 400, whiteSpace: 'pre-wrap' }}>
                  {r.message || 'No message'}
                </dd>
              </div>
            </dl>
          </section>

          <section className={cx(s.card, s.pad)} aria-labelledby="h-h">
            <div className={s.cardHead}>
              <h3 id="h-h">History</h3>
              <span className={s.private}>
                <Icon name="lock" size={12} /> Only you can see this
              </span>
            </div>
            <ol className={s.timeline}>
              {r.activity.map((a) => (
                <li
                  key={a.id}
                  className={
                    a.kind === 'Note'
                      ? s.tlNote
                      : a.kind === 'StatusChanged'
                        ? s.tlStatus
                        : undefined
                  }
                >
                  <div className={s.tlWhen}>
                    {when(a.at)} · {a.who}
                    {a.kind === 'Note' && (
                      <>
                        {' · '}
                        <span className={s.private}>
                          <Icon name="lock" size={12} /> Private
                        </span>
                      </>
                    )}
                  </div>
                  <div className={s.tlWhat}>{a.what}</div>
                  {a.text && <div className={s.tlBody}>{a.text}</div>}
                </li>
              ))}
            </ol>
          </section>
        </div>

        <div className={s.stack} style={{ ['--gap' as string]: '14px' }}>
          {r.alert.state === 'failed' && alertCard}
          {canEdit && (
            <PriceCard
              r={r}
              onSave={(amount) =>
                change(
                  '/price',
                  { amount, version: r.version },
                  `Price saved: ${money(amount)}.`,
                  'money',
                )
              }
            />
          )}
          {canEdit && (
            <FollowUpCard
              r={r}
              onSave={(body) =>
                change('/follow-ups', { ...body, version: r.version }, 'Follow-up logged.')
              }
            />
          )}
          {canEdit && (
            <NoteCard
              onSave={(text) =>
                change('/notes', { text }, 'Note saved. Only you can see it.', 'lock')
              }
            />
          )}
          {r.alert.state !== 'failed' && alertCard}
        </div>
      </div>

      {asking && (
        <StatusSheet
          r={r}
          next={asking}
          onClose={() => setAsking(null)}
          onConfirm={async (extra) => {
            if (
              await change(
                '/status',
                { status: asking, version: r.version, ...extra },
                `Marked as ${asking}.`,
              )
            )
              setAsking(null);
          }}
        />
      )}
      {handling && (
        <HandledSheet
          onClose={() => setHandling(false)}
          onConfirm={async (how) => {
            if (await change('/alert/handled', { how }, 'Marked as handled.')) setHandling(false);
          }}
        />
      )}
    </>
  );
}

function StatusSheet({
  r,
  next,
  onClose,
  onConfirm,
}: {
  r: Detail;
  next: Status;
  onClose: () => void;
  onConfirm: (extra: {
    price?: number;
    scheduledFor?: string;
    cancelReason?: string;
  }) => Promise<void>;
}) {
  const [price, setPrice] = useState(r.quotedPrice?.toString() ?? '');
  const [date, setDate] = useState('');
  const [reason, setReason] = useState(CANCEL_REASONS[0]);
  const [other, setOther] = useState('');
  const [busy, setBusy] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    const extra: { price?: number; scheduledFor?: string; cancelReason?: string } = {};
    if (next === 'Quoted' && price.trim()) extra.price = Number(price.replace(/[^\d.]/g, ''));
    if (next === 'Scheduled' && date) extra.scheduledFor = new Date(date).toISOString();
    if (next === 'Cancelled') extra.cancelReason = reason === 'Other' ? other.trim() : reason;
    await onConfirm(extra);
    setBusy(false);
  };
  const invalid = next === 'Cancelled' && reason === 'Other' && !other.trim();
  return (
    <Sheet
      title={
        next === 'New' && r.status === 'Cancelled' ? 'Reopen this request?' : `Mark as ${next}?`
      }
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Not now</Button>
          <Button
            variant={next === 'Cancelled' ? 'danger' : 'primary'}
            busy={busy}
            disabled={invalid}
            onClick={submit}
          >
            {next === 'New' && r.status === 'Cancelled' ? 'Reopen' : `Mark as ${next}`}
          </Button>
        </>
      }
    >
      <form onSubmit={submit}>
        <p>{STATUS_HELP[next]}</p>
        <p className={cx(s.small, s.muted)} style={{ marginTop: 8 }}>
          {r.name} won&apos;t be told. This goes in the history with the time and your name.
        </p>
        {next === 'Quoted' && (
          <div style={{ marginTop: 12 }}>
            <Field label="Price you quoted (optional)">
              {(p) => (
                <div className={s.money}>
                  <span>$</span>
                  <input
                    {...p}
                    className={s.input}
                    inputMode="decimal"
                    value={price}
                    onChange={(e) => setPrice(e.target.value)}
                  />
                </div>
              )}
            </Field>
          </div>
        )}
        {next === 'Scheduled' && (
          <div style={{ marginTop: 12 }}>
            <Field label="Date and time (optional)">
              {(p) => (
                <input
                  {...p}
                  className={s.input}
                  type="datetime-local"
                  value={date}
                  onChange={(e) => setDate(e.target.value)}
                />
              )}
            </Field>
          </div>
        )}
        {next === 'Cancelled' && (
          <div style={{ marginTop: 12 }}>
            <Field label="Reason (private)">
              {(p) => (
                <select
                  {...p}
                  className={s.input}
                  value={reason}
                  onChange={(e) => setReason(e.target.value)}
                >
                  {CANCEL_REASONS.map((c) => (
                    <option key={c}>{c}</option>
                  ))}
                </select>
              )}
            </Field>
            {reason === 'Other' && (
              <Field label="Say why">
                {(p) => (
                  <input
                    {...p}
                    className={s.input}
                    maxLength={200}
                    value={other}
                    onChange={(e) => setOther(e.target.value)}
                  />
                )}
              </Field>
            )}
          </div>
        )}
      </form>
    </Sheet>
  );
}

function PriceCard({ r, onSave }: { r: Detail; onSave: (amount: number) => Promise<boolean> }) {
  const [value, setValue] = useState(r.quotedPrice?.toString() ?? '');
  const [busy, setBusy] = useState(false);
  const amount = Number(value.replace(/[^\d.]/g, ''));
  return (
    <section className={cx(s.card, s.pad)} aria-labelledby="p-h">
      <div className={s.cardHead}>
        <h3 id="p-h">Your price</h3>
      </div>
      <Field label="Price you quoted" hint="Private. Customers never see this here.">
        {(p) => (
          <div className={s.money}>
            <span>$</span>
            <input
              {...p}
              className={s.input}
              inputMode="decimal"
              placeholder="0"
              value={value}
              onChange={(e) => setValue(e.target.value)}
            />
          </div>
        )}
      </Field>
      <Button
        small
        busy={busy}
        disabled={!value.trim() || Number.isNaN(amount) || amount === r.quotedPrice}
        style={{ marginTop: 10 }}
        onClick={async () => {
          setBusy(true);
          await onSave(amount);
          setBusy(false);
        }}
      >
        Save price
      </Button>
    </section>
  );
}

function FollowUpCard({
  r,
  onSave,
}: {
  r: Detail;
  onSave: (b: { method: string; outcome: string; nextFollowUp: string | null }) => Promise<boolean>;
}) {
  const [method, setMethod] = useState(METHODS[0]);
  const [outcome, setOutcome] = useState(OUTCOMES[0]);
  const [reminder, setReminder] = useState('');
  const [date, setDate] = useState('');
  const [busy, setBusy] = useState(false);
  const next =
    reminder === 'pick'
      ? date
        ? new Date(`${date}T09:00`).toISOString()
        : null
      : reminder
        ? morningIn(Number(reminder))
        : null;
  return (
    <section className={cx(s.card, s.pad)} aria-labelledby="f-h">
      <div className={s.cardHead}>
        <h3 id="f-h">Log a follow-up</h3>
      </div>
      <Field label="How">
        {(p) => (
          <select
            {...p}
            className={s.input}
            value={method}
            onChange={(e) => setMethod(e.target.value)}
          >
            {METHODS.map((m) => (
              <option key={m}>{m}</option>
            ))}
          </select>
        )}
      </Field>
      <Field label="What happened">
        {(p) => (
          <select
            {...p}
            className={s.input}
            value={outcome}
            onChange={(e) => setOutcome(e.target.value)}
          >
            {OUTCOMES.map((o) => (
              <option key={o}>{o}</option>
            ))}
          </select>
        )}
      </Field>
      <Field
        label="Remind me to follow up"
        hint={
          r.followUpDueAt
            ? `Current reminder: ${when(r.followUpDueAt, false)}. Logging this replaces it.`
            : undefined
        }
      >
        {(p) => (
          <select
            {...p}
            className={s.input}
            value={reminder}
            onChange={(e) => setReminder(e.target.value)}
          >
            {REMINDERS.map(([v, l]) => (
              <option key={v} value={v}>
                {l}
              </option>
            ))}
          </select>
        )}
      </Field>
      {reminder === 'pick' && (
        <Field label="Reminder date">
          {(p) => (
            <input
              {...p}
              className={s.input}
              type="date"
              value={date}
              onChange={(e) => setDate(e.target.value)}
            />
          )}
        </Field>
      )}
      <Button
        small
        busy={busy}
        disabled={reminder === 'pick' && !date}
        style={{ marginTop: 12 }}
        onClick={async () => {
          setBusy(true);
          if (await onSave({ method, outcome, nextFollowUp: next })) setReminder('');
          setBusy(false);
        }}
      >
        Log follow-up
      </Button>
    </section>
  );
}

function NoteCard({ onSave }: { onSave: (text: string) => Promise<boolean> }) {
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  return (
    <section className={cx(s.card, s.pad)} aria-labelledby="n-h">
      <div className={s.cardHead}>
        <h3 id="n-h">Private note</h3>
      </div>
      <Field
        label={<span className={s.srOnly}>Private note</span>}
        count={{ value: text.length, max: 2000 }}
      >
        {(p) => (
          <textarea
            {...p}
            className={s.input}
            maxLength={2000}
            placeholder="Gate code, pets, preferences… Only you can see notes."
            value={text}
            onChange={(e) => setText(e.target.value)}
          />
        )}
      </Field>
      <Button
        small
        variant="dark"
        icon="lock"
        busy={busy}
        disabled={!text.trim()}
        style={{ marginTop: 10 }}
        onClick={async () => {
          setBusy(true);
          if (await onSave(text.trim())) setText('');
          setBusy(false);
        }}
      >
        Add note
      </Button>
    </section>
  );
}

function HandledSheet({
  onClose,
  onConfirm,
}: {
  onClose: () => void;
  onConfirm: (how: string) => Promise<void>;
}) {
  const options = [
    'I read it here and contacted the customer',
    'The customer phoned me directly',
    'Other',
  ];
  const [how, setHow] = useState(options[0]);
  const [busy, setBusy] = useState(false);
  return (
    <Sheet
      title="Handled another way?"
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button
            variant="primary"
            busy={busy}
            onClick={async () => {
              setBusy(true);
              await onConfirm(how);
              setBusy(false);
            }}
          >
            Mark as handled
          </Button>
        </>
      }
    >
      <p>
        Use this when you&apos;ve got the request without the email, so it stops asking for
        attention. It won&apos;t be emailed.
      </p>
      <fieldset className={s.fieldset}>
        <legend className={s.label} style={{ marginBottom: 6 }}>
          How did you handle it?
        </legend>
        <div className={s.radioCards}>
          {options.map((o) => (
            <label key={o}>
              <input type="radio" name="how" checked={how === o} onChange={() => setHow(o)} />{' '}
              <span>{o}</span>
            </label>
          ))}
        </div>
      </fieldset>
    </Sheet>
  );
}
