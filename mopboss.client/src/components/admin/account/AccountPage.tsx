'use client';

import { useCallback, useEffect, useState, type FormEvent } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { api, errorText } from '../api';
import { AdminShell } from '../AdminShell';
import { AuthenticatorSteps, type Authenticator } from '../auth/AuthScreens';
import { RecoveryCodes } from '../auth/RecoveryCodes';
import { Icon } from '../icons';
import { useSession } from '../session';
import { Button, Field, Notice, PageHead, PasswordInput, Sheet, cx, s, useUi, when } from '../ui';

type Device = {
  id: string;
  device: string;
  signedInAt: string;
  lastActiveAt: string;
  current: boolean;
};
type Account = {
  name: string;
  email: string;
  roles: string[];
  twoStepOn: boolean;
  recoveryCodesLeft: number;
  devices: Device[];
};
type SecurityEvent = { at: string; what: string; succeeded: boolean };

/** Plain-English meaning of each permission, in the order shown. */
const ABILITIES: Array<[string, string]> = [
  ['Requests.View', 'See customer inquiries and the dashboard'],
  ['Requests.Edit', 'Update inquiries, notes, walkthroughs, quotes and the contact log'],
  ['Alerts.Resolve', 'Retry or resolve request emails that failed'],
  ['Content.Edit', 'Edit pages, business info, services, reviews and announcements'],
  ['Content.Publish', 'Publish changes and bring back earlier versions'],
  ['Media.Manage', 'Upload and manage photos'],
  ['Applications.Manage', 'See job applications, update or delete them'],
  ['People.Manage', 'Invite people, change roles, disable accounts, reset access'],
  ['Audit.View', 'See the whole activity log'],
  ['Settings.Manage', 'Change system settings'],
];

export function AccountPage() {
  return (
    <AdminShell title="Account & security">
      <AccountContent />
    </AdminShell>
  );
}

function AccountContent() {
  const { toast, confirm } = useUi();
  const { setSession, session, can } = useSession();
  const router = useRouter();
  const [account, setAccount] = useState<Account | null>(null);
  const [events, setEvents] = useState<SecurityEvent[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [sheet, setSheet] = useState<'phone' | 'codes' | null>(null);

  const load = useCallback(async () => {
    try {
      const [a, e] = await Promise.all([
        api<Account>('/account'),
        api<SecurityEvent[]>('/account/activity'),
      ]);
      setAccount(a);
      setEvents(e);
    } catch (err) {
      setError(errorText(err));
    }
  }, []);
  useEffect(() => {
    // Initial load from the API.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    load();
  }, [load]);

  const signOutDevice = async (d: Device) => {
    if (
      !(await confirm({
        title: `Sign out ${d.device}?`,
        body: 'That device will need your password and a code to get back in.',
        confirm: 'Sign it out',
      }))
    )
      return;
    try {
      await api(`/account/devices/${d.id}/sign-out`, { method: 'POST', body: {} });
      toast('That device has been signed out.', 'logout');
      load();
    } catch (e) {
      toast(errorText(e), 'alert', true);
    }
  };
  const signOutOthers = async () => {
    if (
      !(await confirm({
        title: 'Sign out everywhere else?',
        body: 'Every other phone and computer will need to sign in again. This device stays signed in.',
        confirm: 'Sign them out',
      }))
    )
      return;
    try {
      const res = await api<{ message: string }>('/account/devices/sign-out-others', {
        method: 'POST',
        body: {},
      });
      toast(res.message, 'logout');
      load();
    } catch (e) {
      toast(errorText(e), 'alert', true);
    }
  };
  const signOutEverywhere = async () => {
    if (
      !(await confirm({
        title: 'Sign out everywhere?',
        body: 'Every device, including this one, will be signed out.',
        confirm: 'Sign out everywhere',
        danger: true,
      }))
    )
      return;
    try {
      await api('/account/sign-out-everywhere', { method: 'POST', body: {} });
      setSession({ state: 'signed-out', user: null });
      router.replace('/admin/sign-in?signedOut=1');
    } catch (e) {
      toast(errorText(e), 'alert', true);
    }
  };

  if (error) return <Notice tone="bad">{error}</Notice>;
  if (!account) return <div className={s.skeleton} />;

  return (
    <>
      <PageHead title="Account & security" sub="Keep your Command Center locked to you." />
      <div className={cx(s.grid, s.g2)} style={{ alignItems: 'start' }}>
        <section className={cx(s.card, s.pad)} aria-labelledby="me-h">
          <div className={s.cardHead}>
            <h2 id="me-h">Your details</h2>
          </div>
          <div className={s.row} style={{ marginBottom: 12 }}>
            <span className={s.avatar} aria-hidden="true">
              {account.name
                .split(' ')
                .map((p) => p[0])
                .slice(0, 2)
                .join('')}
            </span>
            <div>
              <b className={s.ink}>{account.name}</b>
              <div className={cx(s.tiny, s.muted)}>{account.roles.join(', ')} · full access</div>
            </div>
          </div>
          <dl className={s.small} style={{ margin: 0 }}>
            <dt className={s.muted}>Sign-in email</dt>
            <dd style={{ margin: '2px 0 0' }} className={s.ink}>
              {account.email}
            </dd>
          </dl>
          <p className={cx(s.tiny, s.muted)} style={{ marginTop: 8 }}>
            To change your sign-in email, ask whoever looks after your website.
          </p>
        </section>

        <PasswordCard onChanged={load} />

        <section className={cx(s.card, s.pad)} aria-labelledby="tf-h">
          <div className={s.cardHead}>
            <h2 id="tf-h">Two-step sign-in</h2>
            <span className={cx(s.chip, account.twoStepOn ? s.ok : s.bad)}>
              <Icon name={account.twoStepOn ? 'check' : 'alert'} size={14} />
              {account.twoStepOn ? 'On' : 'Off'}
            </span>
          </div>
          <p className={s.small}>
            After your password, you enter a code from your authenticator app. Even someone with
            your password can&apos;t get in.
          </p>
          <div className={cx(s.row, s.wrap)} style={{ marginTop: 12 }}>
            <Button small onClick={() => setSheet('phone')}>
              Set up on a new phone
            </Button>
            <Button small icon="key" onClick={() => setSheet('codes')}>
              New recovery codes
            </Button>
          </div>
          <p
            className={cx(s.tiny, account.recoveryCodesLeft < 3 ? s.err : s.muted)}
            style={{ marginTop: 8 }}
          >
            {account.recoveryCodesLeft} of 10 recovery codes left.
            {account.recoveryCodesLeft < 3 && ' Make new ones soon.'}
          </p>
        </section>

        <section className={cx(s.card, s.pad)} aria-labelledby="dev-h">
          <div className={s.cardHead}>
            <h2 id="dev-h">Where you&apos;re signed in</h2>
          </div>
          <ul className={s.list}>
            {account.devices.map((d) => (
              <li key={d.id} className={s.item} style={{ padding: '10px 0' }}>
                <Icon name="device" size={22} />
                <span className={s.grow}>
                  <b className={s.ink}>{d.device}</b>
                  <div className={cx(s.tiny, s.muted)}>
                    Signed in {when(d.signedInAt)} · last active {when(d.lastActiveAt)}
                  </div>
                </span>
                {d.current ? (
                  <span className={cx(s.chip, s.ok)}>This device</span>
                ) : (
                  <Button small onClick={() => signOutDevice(d)}>
                    Sign out
                  </Button>
                )}
              </li>
            ))}
          </ul>
          <div className={cx(s.row, s.wrap)} style={{ marginTop: 10 }}>
            <Button small onClick={signOutOthers} disabled={account.devices.length < 2}>
              Sign out everywhere else
            </Button>
            <Button small variant="danger" onClick={signOutEverywhere}>
              Sign out everywhere
            </Button>
          </div>
          <p className={cx(s.tiny, s.muted)} style={{ marginTop: 8 }}>
            For safety you&apos;re signed out after an hour without activity, and after 12 hours at
            most.
          </p>
        </section>

        <section className={cx(s.card, s.pad, s.span)} aria-labelledby="pp-h">
          <div className={s.cardHead}>
            <h2 id="pp-h">Your role</h2>
            <span className={cx(s.chip, s.quiet)}>
              {session?.user?.roles.includes('SuperAdmin') ? 'System administrator' : 'Owner'}
            </span>
          </div>
          <ul className={s.checks}>
            {ABILITIES.filter(([perm]) => can(perm)).map(([perm, what]) => (
              <li key={perm}>
                <Icon name="check" size={16} /> {what}
              </li>
            ))}
          </ul>
          <p className={cx(s.small, s.muted)} style={{ marginTop: 10 }}>
            {can('People.Manage') ? (
              <>
                Manage everyone&apos;s accounts in <Link href="/admin/people">People</Link>.
              </>
            ) : (
              'Accounts, security settings and the system are looked after by your system administrator. Nobody can sign up on their own.'
            )}
          </p>
        </section>

        <section className={cx(s.card, s.pad, s.span)} aria-labelledby="act-h">
          <div className={s.cardHead}>
            <h2 id="act-h">Recent security activity</h2>
          </div>
          {events.length ? (
            <ul className={s.feed}>
              {events.map((e, i) => (
                <li key={i}>
                  <span className={s.feedDot}>
                    <Icon name={e.succeeded ? 'shield' : 'alert'} size={17} />
                  </span>
                  <div className={s.grow}>
                    {e.what}
                    <div className={cx(s.tiny, s.muted)}>{when(e.at)}</div>
                  </div>
                </li>
              ))}
            </ul>
          ) : (
            <p className={cx(s.small, s.muted)}>Nothing yet.</p>
          )}
        </section>
      </div>

      {sheet === 'phone' && <NewPhoneSheet onClose={() => setSheet(null)} onDone={load} />}
      {sheet === 'codes' && <NewCodesSheet onClose={() => setSheet(null)} onDone={load} />}
    </>
  );
}

function PasswordCard({ onChanged }: { onChanged: () => void }) {
  const { toast } = useUi();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const res = await api<{ message: string }>('/account/password', {
        method: 'POST',
        body: { currentPassword: current, newPassword: next },
      });
      setCurrent('');
      setNext('');
      toast(res.message, 'lock');
      onChanged();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };
  return (
    <section className={cx(s.card, s.pad)} aria-labelledby="pw-h">
      <div className={s.cardHead}>
        <h2 id="pw-h">Password</h2>
      </div>
      <form onSubmit={submit} noValidate>
        {error && <Notice tone="bad">{error}</Notice>}
        <Field label="Current password">
          {(p) => (
            <PasswordInput
              {...p}
              autoComplete="current-password"
              value={current}
              onChange={(e) => setCurrent(e.target.value)}
            />
          )}
        </Field>
        <Field label="New password" hint="At least 12 characters. A short sentence works well.">
          {(p) => (
            <PasswordInput
              {...p}
              autoComplete="new-password"
              value={next}
              onChange={(e) => setNext(e.target.value)}
            />
          )}
        </Field>
        <Button
          type="submit"
          small
          busy={busy}
          disabled={!current || next.length < 12}
          style={{ marginTop: 12 }}
        >
          Change password
        </Button>
        <p className={cx(s.tiny, s.muted)} style={{ marginTop: 8 }}>
          Changing your password signs out your other devices.
        </p>
      </form>
    </section>
  );
}

function PasswordStep({
  label,
  action,
  onResult,
}: {
  label: string;
  action: string;
  onResult: (result: unknown) => void;
}) {
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      onResult(await api(action, { method: 'POST', body: { password } }));
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };
  return (
    <form onSubmit={submit} noValidate>
      {error && <Notice tone="bad">{error}</Notice>}
      <Field label="Your password">
        {(p) => (
          <PasswordInput
            {...p}
            autoComplete="current-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
        )}
      </Field>
      <Button
        type="submit"
        variant="primary"
        block
        busy={busy}
        disabled={!password}
        style={{ marginTop: 14 }}
      >
        {label}
      </Button>
    </form>
  );
}

function NewPhoneSheet({ onClose, onDone }: { onClose: () => void; onDone: () => void }) {
  const { toast } = useUi();
  const [setup, setSetup] = useState<Authenticator | null>(null);
  return (
    <Sheet title="Set up on a new phone" onClose={onClose}>
      {!setup ? (
        <>
          <Notice tone="warn">
            Your current authenticator app stops working as soon as you continue. Have your new
            phone ready.
          </Notice>
          <div style={{ marginTop: 14 }}>
            <PasswordStep
              label="Continue"
              action="/auth/mfa/replace"
              onResult={(r) => setSetup(r as typeof setup)}
            />
          </div>
        </>
      ) : (
        <AuthenticatorSteps
          setup={setup}
          onConfirmed={() => {
            toast('Your new phone is set up.', 'shield');
            onDone();
            onClose();
          }}
        />
      )}
    </Sheet>
  );
}

function NewCodesSheet({ onClose, onDone }: { onClose: () => void; onDone: () => void }) {
  const [codes, setCodes] = useState<string[] | null>(null);
  return (
    <Sheet title="New recovery codes" onClose={codes ? () => (onDone(), onClose()) : onClose}>
      {codes ? (
        <RecoveryCodes codes={codes} doneLabel="Done" onDone={() => (onDone(), onClose())} />
      ) : (
        <>
          <p className={s.small} style={{ marginBottom: 14 }}>
            You&apos;ll get 10 new codes. Your old codes stop working.
          </p>
          <PasswordStep
            label="Make new codes"
            action="/auth/mfa/recovery-codes"
            onResult={(r) => setCodes((r as { recoveryCodes: string[] }).recoveryCodes)}
          />
        </>
      )}
    </Sheet>
  );
}
