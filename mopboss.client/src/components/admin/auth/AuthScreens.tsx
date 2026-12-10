'use client';

import Image from 'next/image';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react';
import logo from '@/assets/brand/mopboss-logo.png';
import { api, ApiError, errorText } from '../api';
import { Icon } from '../icons';
import { useSession, type SessionState } from '../session';
import { Button, Field, Notice, PasswordInput, cx, s } from '../ui';
import { RecoveryCodes } from './RecoveryCodes';

export function AuthCard({
  title,
  sub,
  children,
  foot,
}: {
  title: string;
  sub?: ReactNode;
  children: ReactNode;
  foot?: ReactNode;
}) {
  return (
    <div className={s.auth}>
      <main className={s.authInner}>
        <div className={cx(s.card, s.authCard)}>
          <div className={s.authLogo}>
            <Image src={logo} alt="Mop Boss" height={52} priority />
            <span className={s.eyebrow}>Command Center</span>
          </div>
          <h1>{title}</h1>
          {sub && <p className={s.authSub}>{sub}</p>}
          {children}
        </div>
        <p className={cx(s.tiny, s.muted, s.authFoot)}>
          <Icon name="lock" size={12} /> Private area. Accounts are created by an administrator;
          there is no sign-up.
        </p>
        {foot}
      </main>
    </div>
  );
}

/** Only same-site Command Center paths are allowed as a destination after sign-in. */
export function safeNext(value: string | null): string {
  return value && value.startsWith('/admin') && !value.startsWith('//') && !value.includes('\\')
    ? value
    : '/admin';
}

const tooMany = (e: unknown) =>
  e instanceof ApiError && e.status === 429
    ? `Too many tries from this device. Wait ${Math.max(1, Math.ceil((e.retryAfterSeconds ?? 300) / 60))} minutes, then try again.`
    : null;

/** Reads #u=…&t=… from a setup or reset link, then removes it from the address bar and history. */
function useLinkToken() {
  const [link, setLink] = useState<{ userId: string; token: string } | null | undefined>(undefined);
  const captured = useRef<{ userId: string; token: string } | null | undefined>(undefined);
  useEffect(() => {
    // Read once on arrival (effects can run twice in development), then clear the address bar.
    if (captured.current === undefined) {
      const params = new URLSearchParams(window.location.hash.slice(1));
      const userId = params.get('u');
      const token = params.get('t');
      captured.current = userId && token ? { userId, token } : null;
      if (window.location.hash) history.replaceState(null, '', window.location.pathname);
    }
    setLink(captured.current);
  }, []);
  return link;
}

// ------------------------------------------------------------------ sign in
export function SignInScreen() {
  const router = useRouter();
  const { session, setSession, refresh } = useSession();
  const [step, setStep] = useState<'password' | 'code' | 'recovery'>('password');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [remember, setRemember] = useState(false);
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [next, setNext] = useState('/admin');

  useEffect(() => {
    const q = new URLSearchParams(window.location.search);
    // Query parameters are only available in the browser.
    /* eslint-disable react-hooks/set-state-in-effect */
    setNext(safeNext(q.get('next')));
    if (q.get('expired')) setInfo('You were signed out. Please sign in again.');
    if (q.get('signedOut')) setInfo('You have signed out.');
    /* eslint-enable react-hooks/set-state-in-effect */
  }, []);
  useEffect(() => {
    if (session?.state === 'signed-in') router.replace(next);
    else if (session?.state === 'mfa-setup') router.replace('/admin/two-step');
    // eslint-disable-next-line react-hooks/set-state-in-effect
    else if (session?.state === 'code-required') setStep((s) => (s === 'password' ? 'code' : s));
  }, [session, router, next]);

  const run = async (fn: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await fn();
    } catch (e) {
      setError(tooMany(e) ?? errorText(e));
    } finally {
      setBusy(false);
    }
  };

  const submitPassword = (e: FormEvent) => {
    e.preventDefault();
    run(async () => {
      const res = await api<SessionState>('/auth/sign-in', {
        method: 'POST',
        body: { email, password, remember },
      });
      setPassword('');
      setSession(res);
      if (res.state === 'code-required') setStep('code');
    });
  };
  const submitCode = (e: FormEvent) => {
    e.preventDefault();
    run(async () => {
      const path = step === 'code' ? '/auth/two-factor' : '/auth/recovery-code';
      const res = await api<SessionState>(path, { method: 'POST', body: { code, remember } });
      setSession(res);
    });
  };
  const startAgain = () =>
    run(async () => {
      await api('/auth/sign-out', { method: 'POST', body: {} });
      await refresh();
      setStep('password');
      setCode('');
    });

  if (step === 'password')
    return (
      <AuthCard title="Welcome back" sub="Sign in to manage Mop Boss.">
        <form onSubmit={submitPassword} noValidate>
          {session?.state === 'unreachable' && session.message && (
            <Notice tone="warn">{session.message}</Notice>
          )}
          {info && <Notice tone="info">{info}</Notice>}
          {error && <Notice tone="bad">{error}</Notice>}
          <div style={{ marginTop: info || error ? 14 : 0 }}>
            <Field label="Email">
              {(p) => (
                <input
                  {...p}
                  className={s.input}
                  type="email"
                  autoComplete="username"
                  value={email}
                  onChange={(e) => setEmail(e.target.value)}
                  required
                />
              )}
            </Field>
            <Field label="Password">
              {(p) => (
                <PasswordInput
                  {...p}
                  autoComplete="current-password"
                  value={password}
                  onChange={(e) => setPassword(e.target.value)}
                  required
                />
              )}
            </Field>
          </div>
          <label className={s.check} style={{ margin: '14px 0 18px' }}>
            <input
              type="checkbox"
              checked={remember}
              onChange={(e) => setRemember(e.target.checked)}
            />
            Keep me signed in on this device (until you sign out or it times out)
          </label>
          <Button type="submit" variant="primary" block busy={busy} disabled={!email || !password}>
            Sign in
          </Button>
          <p className={cx(s.small, s.muted, s.authFoot)}>
            <Link href="/admin/forgot">Forgot your password?</Link>
          </p>
        </form>
      </AuthCard>
    );

  return (
    <AuthCard
      title={step === 'code' ? 'Check your authenticator app' : 'Use a recovery code'}
      sub={
        step === 'code'
          ? 'Enter the 6-digit code for Mop Boss.'
          : 'One of the codes you saved when you turned on two-step sign-in. Each works once.'
      }
    >
      <form onSubmit={submitCode} noValidate>
        {error && <Notice tone="bad">{error}</Notice>}
        <div style={{ marginTop: error ? 14 : 0 }}>
          <Field label={step === 'code' ? '6-digit code' : 'Recovery code'}>
            {(p) => (
              <input
                {...p}
                className={cx(s.input, step === 'code' ? s.otp : s.mono)}
                inputMode={step === 'code' ? 'numeric' : 'text'}
                autoComplete="one-time-code"
                maxLength={step === 'code' ? 7 : 20}
                value={code}
                onChange={(e) => setCode(e.target.value)}
                autoFocus
              />
            )}
          </Field>
        </div>
        <Button
          type="submit"
          variant="primary"
          block
          busy={busy}
          disabled={!code}
          style={{ marginTop: 16 }}
        >
          Continue
        </Button>
      </form>
      <p className={cx(s.small, s.muted, s.authFoot)}>
        {step === 'code' ? (
          <>
            Lost your phone?{' '}
            <button
              type="button"
              className={s.linkBtn}
              onClick={() => (setStep('recovery'), setCode(''), setError(null))}
            >
              Use a recovery code
            </button>
          </>
        ) : (
          <button
            type="button"
            className={s.linkBtn}
            onClick={() => (setStep('code'), setCode(''), setError(null))}
          >
            Back to the app code
          </button>
        )}
        {' · '}
        <button type="button" className={s.linkBtn} onClick={startAgain}>
          Start again
        </button>
      </p>
    </AuthCard>
  );
}

// ------------------------------------------------------------------ forgot password
export function ForgotScreen() {
  const [email, setEmail] = useState('');
  const [sent, setSent] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const res = await api<{ message: string }>('/auth/forgot', {
        method: 'POST',
        body: { email },
      });
      setSent(res.message);
    } catch (err) {
      setError(tooMany(err) ?? errorText(err));
    } finally {
      setBusy(false);
    }
  };
  if (sent)
    return (
      <AuthCard title="Check your email">
        <Notice tone="ok" icon="mail">
          {sent}
        </Notice>
        <p className={cx(s.small, s.muted)} style={{ marginTop: 14 }}>
          The link works once, for 30 minutes. You&apos;ll still use your authenticator app to sign
          in afterwards, and every device will be signed out.
        </p>
        <Link className={cx(s.btn, s.block)} href="/admin/sign-in" style={{ marginTop: 16 }}>
          Back to sign in
        </Link>
      </AuthCard>
    );
  return (
    <AuthCard title="Reset your password" sub="We'll email you a link to choose a new one.">
      <form onSubmit={submit} noValidate>
        {error && <Notice tone="bad">{error}</Notice>}
        <Field label="Your email">
          {(p) => (
            <input
              {...p}
              className={s.input}
              type="email"
              autoComplete="username"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
          )}
        </Field>
        <Button
          type="submit"
          variant="primary"
          block
          busy={busy}
          disabled={!email}
          style={{ marginTop: 16 }}
        >
          Email me a reset link
        </Button>
      </form>
      <p className={cx(s.small, s.muted, s.authFoot)}>
        <Link href="/admin/sign-in">Back to sign in</Link>
      </p>
    </AuthCard>
  );
}

// ------------------------------------------------------------------ choose a password (setup and reset links)
export function LinkPasswordScreen({ mode }: { mode: 'setup' | 'reset' }) {
  const router = useRouter();
  const { setSession } = useSession();
  const link = useLinkToken();
  const [password, setPassword] = useState('');
  const [again, setAgain] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const mismatch = again.length > 0 && again !== password;

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!link || mismatch) return;
    setBusy(true);
    setError(null);
    try {
      if (mode === 'setup') {
        const res = await api<SessionState>('/auth/setup', {
          method: 'POST',
          body: { userId: link.userId, token: link.token, password },
        });
        setSession(res);
        router.replace('/admin/two-step');
      } else {
        const res = await api<{ message: string }>('/auth/reset', {
          method: 'POST',
          body: { userId: link.userId, token: link.token, password },
        });
        setDone(res.message);
      }
    } catch (err) {
      setError(tooMany(err) ?? errorText(err));
    } finally {
      setBusy(false);
    }
  };

  const title = mode === 'setup' ? 'Welcome to the Command Center' : 'Choose a new password';
  if (link === undefined) return <AuthCard title={title}>{null}</AuthCard>;
  if (link === null)
    return (
      <AuthCard title="This link isn't complete">
        <Notice tone="warn">
          Open the link straight from your email. If it still doesn&apos;t work, ask for a new one.
        </Notice>
        <Link
          className={cx(s.btn, s.block)}
          href={mode === 'reset' ? '/admin/forgot' : '/admin/sign-in'}
          style={{ marginTop: 16 }}
        >
          {mode === 'reset' ? 'Ask for a new link' : 'Go to sign in'}
        </Link>
      </AuthCard>
    );
  if (done)
    return (
      <AuthCard title="Password changed">
        <Notice tone="ok">{done}</Notice>
        <Link
          className={cx(s.btn, s.primary, s.block)}
          href="/admin/sign-in"
          style={{ marginTop: 16 }}
        >
          Sign in
        </Link>
      </AuthCard>
    );
  return (
    <AuthCard
      title={title}
      sub={
        mode === 'setup'
          ? 'First, choose your password. Next, you’ll link your phone for two-step sign-in.'
          : 'Your authenticator app stays the same.'
      }
    >
      <form onSubmit={submit} noValidate>
        {error && <Notice tone="bad">{error}</Notice>}
        <Field
          label="New password"
          hint="At least 12 characters. A short sentence you'll remember works well."
        >
          {(p) => (
            <PasswordInput
              {...p}
              autoComplete="new-password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
          )}
        </Field>
        <Field label="Type it again" error={mismatch ? "These don't match yet." : null}>
          {(p) => (
            <PasswordInput
              {...p}
              autoComplete="new-password"
              value={again}
              onChange={(e) => setAgain(e.target.value)}
            />
          )}
        </Field>
        <Button
          type="submit"
          variant="primary"
          block
          busy={busy}
          disabled={password.length < 12 || again !== password}
          style={{ marginTop: 18 }}
        >
          {mode === 'setup' ? 'Save password and continue' : 'Change password'}
        </Button>
      </form>
    </AuthCard>
  );
}

// ------------------------------------------------------------------ two-step enrollment
/** From the API: the key to type, the otpauth link, and the same link as a QR code drawn on the server. */
export type Authenticator = {
  sharedKey: string;
  uri: string;
  qrCode: string;
  alreadyEnabled: boolean;
};

export function AuthenticatorSteps({
  setup,
  onConfirmed,
}: {
  setup: Authenticator;
  onConfirmed: (codes: string[] | null) => void;
}) {
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [copied, setCopied] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const res = await api<{ recoveryCodes: string[] | null }>('/auth/mfa/confirm', {
        method: 'POST',
        body: { code },
      });
      onConfirmed(res.recoveryCodes);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };
  return (
    <form onSubmit={submit} noValidate className={s.stack}>
      <ol className={s.small} style={{ paddingLeft: 18, margin: 0 }}>
        <li>
          Install an authenticator app on your phone if you don&apos;t have one (for example
          Microsoft Authenticator or Google Authenticator).
        </li>
        <li style={{ marginTop: 6 }}>
          <b className={s.ink}>On a computer:</b> scan the code below with the app.{' '}
          <b className={s.ink}>On this phone:</b> tap <i>Add to authenticator app</i>. Can&apos;t
          scan? In the app, choose &ldquo;enter a setup key&rdquo; and type the key below.
        </li>
        <li style={{ marginTop: 6 }}>Type the 6-digit code the app shows.</li>
      </ol>
      {setup.qrCode.startsWith('data:image/png;base64,') && (
        // A data URI drawn by the API: nothing is fetched, so next/image adds nothing here.
        // eslint-disable-next-line @next/next/no-img-element
        <img
          className={s.qrCode}
          src={setup.qrCode}
          width={220}
          height={220}
          alt="QR code for your authenticator app. If you can't scan it, type the setup key below."
        />
      )}
      <a className={cx(s.btn, s.dark, s.block)} href={setup.uri}>
        <Icon name="phone" size={18} /> Add to authenticator app
      </a>
      <div>
        <div className={cx(s.keyBox, s.mono)} aria-label="Setup key">
          {setup.sharedKey}
        </div>
        <div className={s.row} style={{ justifyContent: 'center', marginTop: 6 }}>
          <button
            type="button"
            className={s.linkBtn}
            onClick={() =>
              navigator.clipboard
                ?.writeText(setup.sharedKey.replace(/ /g, ''))
                .then(() => setCopied(true))
            }
          >
            {copied ? 'Copied' : 'Copy the key'}
          </button>
          <span className={cx(s.tiny, s.muted)}>Account: Mop Boss Command Center</span>
        </div>
      </div>
      {error && <Notice tone="bad">{error}</Notice>}
      <Field label="6-digit code from the app">
        {(p) => (
          <input
            {...p}
            className={cx(s.input, s.otp)}
            inputMode="numeric"
            autoComplete="one-time-code"
            maxLength={7}
            value={code}
            onChange={(e) => setCode(e.target.value)}
          />
        )}
      </Field>
      <Button
        type="submit"
        variant="primary"
        block
        busy={busy}
        disabled={code.replace(/\D/g, '').length !== 6}
      >
        Confirm
      </Button>
    </form>
  );
}

export function TwoStepSetupScreen() {
  const router = useRouter();
  const { session, refresh } = useSession();
  const [setup, setSetup] = useState<Authenticator | null>(null);
  const [codes, setCodes] = useState<string[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const requested = useRef(false);

  useEffect(() => {
    if (!session) return;
    if (session.state === 'signed-out' || session.state === 'code-required') {
      router.replace('/admin/sign-in');
      return;
    }
    if (session.state === 'signed-in' && !codes) {
      router.replace('/admin');
      return;
    }
    if (session.state === 'mfa-setup' && !setup && !requested.current) {
      requested.current = true;
      api<Authenticator>('/auth/mfa')
        .then(setSetup)
        .catch((e) => setError(errorText(e)));
    }
  }, [session, setup, codes, router]);

  if (codes)
    return (
      <AuthCard
        title="Save your recovery codes"
        sub="If you lose your phone, each code signs you in once."
      >
        <RecoveryCodes
          codes={codes}
          onDone={() => refresh().then(() => router.replace('/admin'))}
        />
      </AuthCard>
    );
  return (
    <AuthCard
      title="Turn on two-step sign-in"
      sub="Your password plus a code from your phone keeps the Command Center yours."
    >
      {error && <Notice tone="bad">{error}</Notice>}
      {setup ? (
        <AuthenticatorSteps setup={setup} onConfirmed={(c) => setCodes(c ?? [])} />
      ) : (
        !error && <div className={s.skeleton} />
      )}
    </AuthCard>
  );
}
