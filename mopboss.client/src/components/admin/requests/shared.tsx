'use client';

import { Icon, type IconName } from '../icons';
import { cx, s } from '../ui';

export type Status = 'New' | 'Contacted' | 'Quoted' | 'Scheduled' | 'Completed' | 'Cancelled';
export const LIFECYCLE: Status[] = ['New', 'Contacted', 'Quoted', 'Scheduled', 'Completed'];
export const STATUS_HELP: Record<Status, string> = {
  New: 'Just came in. Nobody has replied yet.',
  Contacted: "You've been in touch. Waiting to send a price.",
  Quoted: "You've sent a price. Waiting for a yes.",
  Scheduled: 'The job is booked.',
  Completed: 'The job is done.',
  Cancelled: "This one isn't going ahead.",
};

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
  return <span className={cx(s.chip, s.dot, cls)}>{status}</span>;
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
