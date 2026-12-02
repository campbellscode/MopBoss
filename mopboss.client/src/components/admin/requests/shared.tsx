'use client';

import { Icon, type IconName } from '../icons';
import { cx, s } from '../ui';

export type Status =
  | 'New'
  | 'Contacted'
  | 'WalkthroughScheduled'
  | 'WalkthroughCompleted'
  | 'Quoted'
  | 'Scheduled'
  | 'Completed'
  | 'Cancelled';
/** The usual order an inquiry moves through. Closed or cancelled can happen at any point. */
export const LIFECYCLE: Status[] = [
  'New',
  'Contacted',
  'WalkthroughScheduled',
  'WalkthroughCompleted',
  'Quoted',
  'Scheduled',
  'Completed',
];
/** Open work: everything not finished or closed. */
export const OPEN: Status[] = LIFECYCLE.filter((st) => st !== 'Completed');
export const STATUS_LABEL: Record<Status, string> = {
  New: 'New inquiry',
  Contacted: 'Contacted',
  WalkthroughScheduled: 'Walkthrough scheduled',
  WalkthroughCompleted: 'Walkthrough completed',
  Quoted: 'Quote provided',
  Scheduled: 'Cleaning scheduled',
  Completed: 'Completed',
  Cancelled: 'Closed or cancelled',
};
/** Short labels for the step tracker. */
export const STATUS_SHORT: Record<Status, string> = {
  New: 'New',
  Contacted: 'Contacted',
  WalkthroughScheduled: 'Walkthrough set',
  WalkthroughCompleted: 'Walked through',
  Quoted: 'Quoted',
  Scheduled: 'Cleaning set',
  Completed: 'Done',
  Cancelled: 'Closed',
};
export const STATUS_HELP: Record<Status, string> = {
  New: 'Just came in. Nobody has replied yet.',
  Contacted: "You've been in touch. Next: arrange a walkthrough.",
  WalkthroughScheduled: 'A walkthrough is on the calendar.',
  WalkthroughCompleted: "You've seen the home. Next: give them your quote.",
  Quoted: "You've given your quote. Waiting for a yes.",
  Scheduled: 'The cleaning is booked.',
  Completed: 'The cleaning is done.',
  Cancelled: "This one isn't going ahead, or it's closed.",
};
export const statusLabel = (status: string) => STATUS_LABEL[status as Status] ?? status;

export type AlertState = 'sent' | 'pending' | 'failed' | 'handled' | 'suppressed' | 'none';
const ALERTS: Record<AlertState, [string, IconName, string]> = {
  sent: [s.ok, 'check', 'Emailed to you'],
  pending: [s.wait, 'clock', 'Sending soon'],
  failed: [s.bad, 'alert', 'Not emailed: needs you'],
  handled: [s.quiet, 'check', 'Handled another way'],
  suppressed: [s.quiet, 'eye', 'Test mode: not emailed'],
  none: [s.quiet, 'clock', 'No alert'],
};

export function StatusChip({ status }: { status: string }) {
  const cls = (s as Record<string, string>)[`st${status}`];
  return <span className={cx(s.chip, s.dot, cls)}>{statusLabel(status)}</span>;
}

export function AlertChip({ state }: { state: AlertState }) {
  const [cls, icon, label] = ALERTS[state] ?? ALERTS.none;
  return (
    <span className={cx(s.chip, cls)}>
      <Icon name={icon} size={14} />
      {label}
    </span>
  );
}

export const money = (n: number) =>
  n.toLocaleString('en-US', { style: 'currency', currency: 'USD' });

/** End of today in this device's time zone, for "follow up today". */
export function endOfToday(): string {
  const d = new Date();
  d.setHours(23, 59, 59, 999);
  return d.toISOString();
}

const pad = (n: number) => String(n).padStart(2, '0');

/**
 * A datetime-local value ("2026-12-08T10:00") as an ISO time with this device's offset
 * ("2026-12-08T10:00:00-05:00"), so the history says the time Linda picked, not UTC.
 */
export function localIso(value: string): string | null {
  if (!value) return null;
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return null;
  const offset = -d.getTimezoneOffset();
  const sign = offset >= 0 ? '+' : '-';
  const abs = Math.abs(offset);
  return (
    `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}` +
    `T${pad(d.getHours())}:${pad(d.getMinutes())}:00${sign}${pad(Math.floor(abs / 60))}:${pad(abs % 60)}`
  );
}

/** An ISO time as a datetime-local value in this device's time zone. */
export function toLocalInput(iso: string | null): string {
  if (!iso) return '';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return '';
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}
