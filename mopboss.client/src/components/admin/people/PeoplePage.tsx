'use client';

import { useCallback, useEffect, useState } from 'react';
import { api, ApiError, errorText } from '../api';
import { AdminShell } from '../AdminShell';
import { Icon } from '../icons';
import { useSession } from '../session';
import { Button, Field, Notice, PageHead, Sheet, cx, s, useUi, when } from '../ui';

export type Person = {
  id: string;
  name: string;
  email: string;
  role: string;
  roleLabel: string;
  status: 'Invited' | 'SetupIncomplete' | 'Active' | 'Locked' | 'Disabled';
  twoStep: boolean;
  recoveryCodesLeft: number;
  lockedUntil: string | null;
  createdAt: string;
  lastSeen: string | null;
  signedInDevices: number;
  isYou: boolean;
  token: string;
};
type People = { people: Person[]; emailDelivers: boolean; roles: string[] };
type LinkResult = { person: Person; emailed: boolean; link: string | null; message: string };

const ROLE_INFO: Record<string, [string, string]> = {
  SuperAdmin: [
    'System administrator',
    'Everything, including people, security, the activity log and system settings.',
  ],
  Owner: [
    'Owner',
    'Runs the business website: requests, alerts, pages, services, photos, reviews, publishing. Not people or security.',
  ],
};

const STATUS: Record<Person['status'], [string, string]> = {
  Active: ['Active', s.ok],
  Invited: ['Invited', s.wait],
  SetupIncomplete: ['Two-step not set up', s.wait],
  Locked: ['Paused (wrong passwords)', s.bad],
  Disabled: ['Disabled', s.quiet],
};

export function PeoplePage() {
  const { can } = useSession();
  if (!can('People.Manage')) return <SystemOnly title="People" />;
  return <People />;
}

/** Shown instead of a system page to someone without the permission (the API refuses anyway). */
export function SystemOnly({ title }: { title: string }) {
  return (
    <AdminShell title={title}>
      <PageHead title={title} />
      <Notice tone="info" icon="lock">
        This section is for your system administrator. Everything for running your business website
        is in the menu.
      </Notice>
    </AdminShell>
  );
}

function People() {
  const [data, setData] = useState<People | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [open, setOpen] = useState<Person | null>(null);
  const [inviting, setInviting] = useState(false);
  const [shownLink, setShownLink] = useState<LinkResult | null>(null);

  const load = useCallback(() => {
    api<People>('/people')
      .then((d) => {
        setData(d);
        setError(null);
      })
      .catch((e) => setError(errorText(e)));
  }, []);
  useEffect(() => {
    load();
  }, [load]);

  const replace = (p: Person) =>
    setData((d) => d && { ...d, people: d.people.map((x) => (x.id === p.id ? p : x)) });

  return (
    <AdminShell title="People">
      <PageHead
        title="People"
        sub="Who can sign in to the Command Center. Nobody can sign up on their own."
      >
        <Button variant="primary" icon="plus" onClick={() => setInviting(true)}>
          Invite someone
        </Button>
      </PageHead>
      {error && <Notice tone="bad">{error}</Notice>}
      {!data && !error && <div className={s.skeleton} />}
      {data && !data.emailDelivers && (
        <div style={{ marginBottom: 12 }}>
          <Notice tone="info">
            Email isn&apos;t configured on this server, so invitations show a one-time link for you
            to pass on privately instead of being emailed.
          </Notice>
        </div>
      )}
      {data && (
        <ul className={cx(s.list, s.card)}>
          {data.people.map((p) => {
            const [label, cls] = STATUS[p.status];
            return (
              <li key={p.id} className={s.item}>
                <span className={s.grow} style={{ minWidth: 200 }}>
                  <b className={s.ink}>
                    {p.name}
                    {p.isYou ? ' (you)' : ''}
                  </b>
                  <div className={cx(s.tiny, s.muted)}>
                    {p.email} · {p.roleLabel}
                    {p.lastSeen ? ` · last seen ${when(p.lastSeen).toLowerCase()}` : ''}
                  </div>
                </span>
                <span className={cx(s.chip, cls)}>{label}</span>
                {p.status !== 'Invited' && (
                  <span className={cx(s.chip, p.twoStep ? s.ok : s.wait)}>
                    <Icon name="shield" size={14} /> {p.twoStep ? 'Two-step on' : 'Two-step off'}
                  </span>
                )}
                <Button small onClick={() => setOpen(p)}>
                  {p.isYou ? 'View' : 'Manage'}
                </Button>
              </li>
            );
          })}
        </ul>
      )}
      <p className={cx(s.small, s.muted)} style={{ marginTop: 12 }}>
        To change your own password, authenticator or devices, use Account &amp; security.
      </p>

      {inviting && data && (
        <InviteSheet
          roles={data.roles}
          onClose={() => setInviting(false)}
          onDone={(r) => {
            setInviting(false);
            setData((d) => d && { ...d, people: [...d.people, r.person] });
            if (r.link) setShownLink(r);
          }}
        />
      )}
      {open && data && (
        <PersonSheet
          person={open}
          roles={data.roles}
          emailDelivers={data.emailDelivers}
          onClose={() => setOpen(null)}
          onChanged={(p) => {
            replace(p);
            setOpen(p);
          }}
          onLink={(r) => {
            replace(r.person);
            setOpen(null);
            if (r.link) setShownLink(r);
          }}
          onStale={() => {
            setOpen(null);
            load();
          }}
        />
      )}
      {shownLink && <LinkSheet result={shownLink} onClose={() => setShownLink(null)} />}
    </AdminShell>
  );
}

function InviteSheet({
  roles,
  onClose,
  onDone,
}: {
  roles: string[];
  onClose: () => void;
  onDone: (r: LinkResult) => void;
}) {
  const [email, setEmail] = useState('');
  const [name, setName] = useState('');
  const [role, setRole] = useState(roles.includes('Owner') ? 'Owner' : roles[0]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const { toast } = useUi();
  return (
    <Sheet
      title="Invite someone"
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button
            variant="primary"
            busy={busy}
            disabled={!email.trim()}
            onClick={async () => {
              setBusy(true);
              setError(null);
              try {
                const r = await api<LinkResult>('/people', {
                  method: 'POST',
                  body: { email: email.trim(), name: name.trim(), role },
                });
                if (r.emailed) toast(r.message, 'mail');
                onDone(r);
              } catch (e) {
                setError(errorText(e));
              } finally {
                setBusy(false);
              }
            }}
          >
            Send invitation
          </Button>
        </>
      }
    >
      {error && <Notice tone="bad">{error}</Notice>}
      <Field label="Their name">
        {(p) => (
          <input
            {...p}
            className={s.input}
            maxLength={80}
            value={name}
            onChange={(e) => setName(e.target.value)}
          />
        )}
      </Field>
      <Field label="Their email">
        {(p) => (
          <input
            {...p}
            className={s.input}
            type="email"
            inputMode="email"
            autoComplete="off"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
          />
        )}
      </Field>
      <RolePicker roles={roles} value={role} onChange={setRole} />
      <p className={cx(s.tiny, s.muted)} style={{ marginTop: 10 }}>
        They get a private link that works once, for 30 minutes. They choose their own password and
        must set up an authenticator app before anything else works.
      </p>
    </Sheet>
  );
}

function RolePicker({
  roles,
  value,
  onChange,
}: {
  roles: string[];
  value: string;
  onChange: (r: string) => void;
}) {
  return (
    <fieldset className={s.fieldset}>
      <legend className={s.label} style={{ marginBottom: 6 }}>
        Role
      </legend>
      <div className={s.radioCards}>
        {roles.map((r) => (
          <label key={r}>
            <input type="radio" name="role" checked={value === r} onChange={() => onChange(r)} />{' '}
            <span>
              <b>{ROLE_INFO[r]?.[0] ?? r}</b>
              <br />
              <small className={s.muted}>{ROLE_INFO[r]?.[1]}</small>
            </span>
          </label>
        ))}
      </div>
    </fieldset>
  );
}

function PersonSheet({
  person: p,
  roles,
  emailDelivers,
  onClose,
  onChanged,
  onLink,
  onStale,
}: {
  person: Person;
  roles: string[];
  emailDelivers: boolean;
  onClose: () => void;
  onChanged: (p: Person) => void;
  onLink: (r: LinkResult) => void;
  onStale: () => void;
}) {
  const { toast, confirm } = useUi();
  const [busy, setBusy] = useState(false);
  const [role, setRole] = useState(p.role);
  const url = (action: string) => `/people/${p.id}/${action}`;

  const run = async (fn: () => Promise<void>) => {
    setBusy(true);
    try {
      await fn();
    } catch (e) {
      toast(errorText(e), 'alert', true);
      if (e instanceof ApiError && e.status === 409) onStale();
    } finally {
      setBusy(false);
    }
  };
  const act = (action: string, message: string, body: object = {}) =>
    run(async () => {
      const next = await api<Person>(url(action), {
        method: 'POST',
        body: { token: p.token, ...body },
      });
      toast(message);
      onChanged(next);
    });
  const withLink = (action: string) =>
    run(async () => {
      const r = await api<LinkResult>(url(action), { method: 'POST', body: { token: p.token } });
      if (r.emailed) toast(r.message, 'mail');
      onLink(r);
    });
  const ask = async (title: string, body: string, ok: string, danger = false) =>
    confirm({ title, body, confirm: ok, cancel: 'Not now', danger });

  return (
    <Sheet title={p.name} onClose={onClose}>
      <dl className={s.dl}>
        <div>
          <dt>Email</dt>
          <dd>{p.email}</dd>
        </div>
        <div>
          <dt>Role</dt>
          <dd>{p.roleLabel}</dd>
        </div>
        <div>
          <dt>Status</dt>
          <dd>
            {STATUS[p.status][0]}
            {p.lockedUntil ? ` until ${when(p.lockedUntil).toLowerCase()}` : ''}
          </dd>
        </div>
        <div>
          <dt>Two-step sign-in</dt>
          <dd>
            {p.twoStep ? `On · ${p.recoveryCodesLeft} recovery codes left` : 'Not set up yet'}
          </dd>
        </div>
        <div>
          <dt>Signed in on</dt>
          <dd>
            {p.signedInDevices} device{p.signedInDevices === 1 ? '' : 's'}
            {p.lastSeen ? ` · last seen ${when(p.lastSeen).toLowerCase()}` : ''}
          </dd>
        </div>
        <div>
          <dt>Added</dt>
          <dd>{when(p.createdAt, false)}</dd>
        </div>
      </dl>

      {p.isYou ? (
        <p className={cx(s.small, s.muted)} style={{ marginTop: 12 }}>
          This is you. Change your password, authenticator or devices in Account &amp; security.
        </p>
      ) : (
        <div className={s.stack} style={{ ['--gap' as string]: '14px', marginTop: 14 }}>
          {p.status !== 'Disabled' && (
            <div>
              <RolePicker roles={roles} value={role} onChange={setRole} />
              {role !== p.role && (
                <Button
                  small
                  variant="primary"
                  busy={busy}
                  style={{ marginTop: 8 }}
                  onClick={async () =>
                    (await ask(
                      `Make ${p.name} ${ROLE_INFO[role]?.[0] ?? role}?`,
                      'They are signed out everywhere and get the new access when they sign in again.',
                      'Change role',
                    )) && act('role', 'Role changed.', { role })
                  }
                >
                  Change role
                </Button>
              )}
            </div>
          )}
          <div className={cx(s.row, s.wrap)} style={{ gap: 8 }}>
            {p.status === 'Invited' && (
              <Button small icon="mail" busy={busy} onClick={() => withLink('resend')}>
                Resend invitation
              </Button>
            )}
            {p.status === 'Locked' && (
              <Button small icon="lock" busy={busy} onClick={() => act('unlock', 'Unlocked.')}>
                Unlock
              </Button>
            )}
            {p.signedInDevices > 0 && (
              <Button
                small
                icon="logout"
                busy={busy}
                onClick={async () =>
                  (await ask(
                    `Sign ${p.name} out everywhere?`,
                    'Every device they are signed in on is signed out straight away.',
                    'Sign out everywhere',
                  )) && act('sign-out-everywhere', 'Signed out everywhere.')
                }
              >
                Sign out everywhere
              </Button>
            )}
            {(p.status === 'Active' || p.status === 'Locked') && emailDelivers && (
              <Button
                small
                icon="key"
                busy={busy}
                onClick={() =>
                  run(async () => {
                    const r = await api<{ message: string }>(url('password-reset'), {
                      method: 'POST',
                      body: { token: p.token },
                    });
                    toast(r.message, 'mail');
                  })
                }
              >
                Send password reset
              </Button>
            )}
          </div>
          <div className={cx(s.row, s.wrap)} style={{ gap: 8 }}>
            {p.status !== 'Invited' && p.status !== 'Disabled' && (
              <Button
                small
                variant="danger"
                busy={busy}
                onClick={async () =>
                  (await ask(
                    `Reset ${p.name}'s access?`,
                    'Only for a lost phone and lost recovery codes. Their password and authenticator are cleared, every device is signed out, and they get a new activation link to set everything up again.',
                    'Reset access',
                    true,
                  )) && withLink('reset-access')
                }
              >
                Reset access
              </Button>
            )}
            {p.status === 'Disabled' ? (
              <Button small busy={busy} onClick={() => act('enable', 'Account enabled.')}>
                Enable account
              </Button>
            ) : (
              <Button
                small
                variant="danger"
                busy={busy}
                onClick={async () =>
                  (await ask(
                    `Disable ${p.name}'s account?`,
                    "They are signed out everywhere and can't sign in or use any link until you enable the account again. Nothing is deleted.",
                    'Disable',
                    true,
                  )) && act('disable', 'Account disabled.')
                }
              >
                Disable account
              </Button>
            )}
          </div>
        </div>
      )}
    </Sheet>
  );
}

function LinkSheet({ result, onClose }: { result: LinkResult; onClose: () => void }) {
  const { toast } = useUi();
  return (
    <Sheet
      title="Activation link"
      onClose={onClose}
      footer={
        <>
          <Button
            icon="copy"
            onClick={async () => {
              try {
                await navigator.clipboard.writeText(result.link ?? '');
                toast('Copied.');
              } catch {
                toast("Couldn't copy. Select the link and copy it.", 'alert', true);
              }
            }}
          >
            Copy link
          </Button>
          <Button variant="primary" onClick={onClose}>
            Done
          </Button>
        </>
      }
    >
      <Notice tone="warn">{result.message}</Notice>
      <p className={cx(s.small)} style={{ marginTop: 10 }}>
        For <b>{result.person.name}</b> ({result.person.email}). It works once, for 30 minutes, and
        is shown only now.
      </p>
      <input
        className={s.input}
        readOnly
        value={result.link ?? ''}
        aria-label="Activation link"
        onFocus={(e) => e.currentTarget.select()}
      />
    </Sheet>
  );
}
