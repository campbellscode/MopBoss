'use client';

import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useId,
  useRef,
  useState,
  type ButtonHTMLAttributes,
  type ReactNode,
} from 'react';
import { Icon, type IconName } from './icons';
import s from './admin.module.css';

export { s };
export const cx = (...names: Array<string | false | null | undefined>) =>
  names.filter(Boolean).join(' ');

// ------------------------------------------------------------------ buttons
type Variant = 'primary' | 'dark' | 'ghost' | 'danger' | 'plain';
export function Button({
  variant = 'plain',
  small,
  block,
  icon,
  busy,
  children,
  className,
  disabled,
  ...rest
}: ButtonHTMLAttributes<HTMLButtonElement> & {
  variant?: Variant;
  small?: boolean;
  block?: boolean;
  icon?: IconName;
  busy?: boolean;
}) {
  return (
    <button
      type="button"
      {...rest}
      disabled={disabled || busy}
      aria-busy={busy || undefined}
      className={cx(
        s.btn,
        variant !== 'plain' && s[variant],
        small && s.sm,
        block && s.block,
        busy && s.loading,
        className,
      )}
    >
      {icon && <Icon name={icon} size={18} />}
      {children}
    </button>
  );
}

export function PageHead({
  title,
  sub,
  children,
}: {
  title: ReactNode;
  sub?: ReactNode;
  children?: ReactNode;
}) {
  return (
    <div className={s.pageHead}>
      <div>
        <h1>{title}</h1>
        {sub && <p>{sub}</p>}
      </div>
      {children && <div className={s.actions}>{children}</div>}
    </div>
  );
}

export function Notice({
  tone,
  icon,
  children,
}: {
  tone: 'bad' | 'ok' | 'info' | 'warn';
  icon?: IconName;
  children: ReactNode;
}) {
  const cls = { bad: s.noticeBad, ok: s.noticeOk, info: s.noticeInfo, warn: s.noticeWarn }[tone];
  return (
    <div className={cx(s.notice, cls)} role={tone === 'bad' ? 'alert' : undefined}>
      <Icon
        name={icon ?? (tone === 'ok' ? 'check' : tone === 'info' ? 'shield' : 'alert')}
        size={18}
      />
      <span>{children}</span>
    </div>
  );
}

// ------------------------------------------------------------------ form fields
export function Field({
  label,
  hint,
  error,
  children,
  count,
}: {
  label: ReactNode;
  hint?: ReactNode;
  error?: string | null;
  count?: { value: number; max: number };
  children: (props: {
    id: string;
    'aria-describedby'?: string;
    'aria-invalid'?: boolean;
  }) => ReactNode;
}) {
  const id = useId();
  const describedBy =
    [hint ? `${id}-h` : null, error ? `${id}-e` : null].filter(Boolean).join(' ') || undefined;
  return (
    <div className={s.field}>
      <label className={s.label} htmlFor={id}>
        {label}
      </label>
      {children({ id, 'aria-describedby': describedBy, 'aria-invalid': error ? true : undefined })}
      {(hint || count) && (
        <div className={cx(s.row, s.between)}>
          <span className={s.hint} id={`${id}-h`}>
            {hint}
          </span>
          {count && (
            <span className={cx(s.count, count.value > count.max && s.over)} aria-live="polite">
              {count.value} / {count.max}
            </span>
          )}
        </div>
      )}
      {error && (
        <span className={s.err} id={`${id}-e`} role="alert">
          {error}
        </span>
      )}
    </div>
  );
}

export function PasswordInput(props: React.InputHTMLAttributes<HTMLInputElement>) {
  const [shown, setShown] = useState(false);
  return (
    <div className={s.pw}>
      <input {...props} type={shown ? 'text' : 'password'} className={s.input} />
      <button
        type="button"
        className={cx(s.iconBtn, s.iconBtnSm)}
        onClick={() => setShown(!shown)}
        aria-label={shown ? 'Hide password' : 'Show password'}
        aria-pressed={shown}
      >
        <Icon name={shown ? 'eyeOff' : 'eye'} size={18} />
      </button>
    </div>
  );
}

export function Toggle({
  label,
  checked,
  onChange,
  disabled,
  describedBy,
}: {
  label: ReactNode;
  checked: boolean;
  onChange: (value: boolean) => void;
  disabled?: boolean;
  describedBy?: string;
}) {
  return (
    <label className={s.switch}>
      <input
        type="checkbox"
        role="switch"
        checked={checked}
        disabled={disabled}
        aria-describedby={describedBy}
        onChange={(e) => onChange(e.target.checked)}
      />
      <span className={s.track} />
      <span>{label}</span>
    </label>
  );
}

// ------------------------------------------------------------------ sheet (dialog)
export function Sheet({
  title,
  onClose,
  children,
  footer,
  wide,
}: {
  title: ReactNode;
  onClose: () => void;
  children: ReactNode;
  footer?: ReactNode;
  wide?: boolean;
}) {
  const ref = useRef<HTMLDivElement>(null);
  const titleId = useId();
  useEffect(() => {
    const previous = document.activeElement as HTMLElement | null;
    const first = ref.current?.querySelector<HTMLElement>(
      'input, textarea, select, [contenteditable], button:not([data-close])',
    );
    (first ?? ref.current)?.focus();
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
      if (e.key === 'Tab' && ref.current) {
        const items = [
          ...ref.current.querySelectorAll<HTMLElement>(
            'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])',
          ),
        ];
        if (!items.length) return;
        const [a, z] = [items[0], items[items.length - 1]];
        if (e.shiftKey && document.activeElement === a) {
          e.preventDefault();
          z.focus();
        } else if (!e.shiftKey && document.activeElement === z) {
          e.preventDefault();
          a.focus();
        }
      }
    };
    document.addEventListener('keydown', onKey);
    const overflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    return () => {
      document.removeEventListener('keydown', onKey);
      document.body.style.overflow = overflow;
      previous?.focus?.();
    };
  }, [onClose]);
  return (
    <div className={s.overlay} onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div
        ref={ref}
        className={cx(s.sheet, wide && s.sheetWide)}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        tabIndex={-1}
      >
        <div className={s.grabber} />
        <div className={s.sheetHead}>
          <h2 id={titleId}>{title}</h2>
          <button
            type="button"
            data-close
            className={cx(s.iconBtn, s.iconBtnSm)}
            onClick={onClose}
            aria-label="Close"
          >
            <Icon name="x" />
          </button>
        </div>
        <div>{children}</div>
        {footer && <div className={s.sheetFoot}>{footer}</div>}
      </div>
    </div>
  );
}

// ------------------------------------------------------------------ toasts and confirmations
type Toast = { id: number; text: string; icon: IconName; bad?: boolean };
type ConfirmOptions = {
  title: string;
  body?: ReactNode;
  confirm: string;
  cancel?: string;
  danger?: boolean;
};
type Ui = {
  toast: (text: string, icon?: IconName, bad?: boolean) => void;
  confirm: (options: ConfirmOptions) => Promise<boolean>;
};
const UiContext = createContext<Ui | null>(null);

export function UiProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([]);
  const [pending, setPending] = useState<
    (ConfirmOptions & { resolve: (ok: boolean) => void }) | null
  >(null);
  const toast = useCallback((text: string, icon: IconName = 'check', bad = false) => {
    const id = Date.now() + Math.random();
    setToasts((t) => [...t, { id, text, icon, bad }]);
    setTimeout(() => setToasts((t) => t.filter((x) => x.id !== id)), bad ? 7000 : 4200);
  }, []);
  const confirm = useCallback(
    (options: ConfirmOptions) =>
      new Promise<boolean>((resolve) => setPending({ ...options, resolve })),
    [],
  );
  const close = (ok: boolean) => {
    pending?.resolve(ok);
    setPending(null);
  };
  return (
    <UiContext.Provider value={{ toast, confirm }}>
      {children}
      <div className={s.toasts} aria-live="polite">
        {toasts.map((t) => (
          <div
            key={t.id}
            className={cx(s.toast, t.bad && s.toastBad)}
            role={t.bad ? 'alert' : 'status'}
          >
            <Icon name={t.icon} size={18} />
            <span>{t.text}</span>
          </div>
        ))}
      </div>
      {pending && (
        <Sheet
          title={pending.title}
          onClose={() => close(false)}
          footer={
            <>
              <Button onClick={() => close(false)}>{pending.cancel ?? 'Cancel'}</Button>
              <Button variant={pending.danger ? 'danger' : 'primary'} onClick={() => close(true)}>
                {pending.confirm}
              </Button>
            </>
          }
        >
          {typeof pending.body === 'string' ? <p>{pending.body}</p> : pending.body}
        </Sheet>
      )}
    </UiContext.Provider>
  );
}

export function useUi(): Ui {
  const ui = useContext(UiContext);
  if (!ui) throw new Error('useUi must be used inside UiProvider');
  return ui;
}

/** "Today, 9:14 AM" / "Yesterday, 6:30 PM" / "Mon, Nov 24, 4:10 PM" in the viewer's time zone. */
export function when(iso: string | Date, withTime = true): string {
  const d = typeof iso === 'string' ? new Date(iso) : iso;
  const now = new Date();
  const day = (x: Date) => new Date(x.getFullYear(), x.getMonth(), x.getDate()).getTime();
  const diff = Math.round((day(now) - day(d)) / 86_400_000);
  const time = d.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' });
  const date =
    diff === 0
      ? 'Today'
      : diff === 1
        ? 'Yesterday'
        : d.toLocaleDateString('en-US', {
            weekday: 'short',
            month: 'short',
            day: 'numeric',
            ...(d.getFullYear() !== now.getFullYear() ? { year: 'numeric' } : {}),
          });
  return withTime ? `${date}, ${time}` : date;
}
