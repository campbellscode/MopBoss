'use client';

import Image from 'next/image';
import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { useEffect, useState, type ReactNode } from 'react';
import logo from '@/assets/brand/mopboss-logo.png';
import { api } from './api';
import { Icon, type IconName } from './icons';
import { confirmLeave } from './content/useDocument';
import { RequireSignIn, useSession } from './session';
import { Sheet, cx, s } from './ui';

export type NavItem = {
  href: string;
  label: string;
  /** Shorter label for the phone tab bar. */
  short?: string;
  icon: IconName;
  group?: string;
  permission?: string;
  badge?: number;
};

/** Every section of the Command Center, in menu order. */
export const NAV: NavItem[] = [
  { href: '/admin', label: 'Home', icon: 'home' },
  {
    href: '/admin/requests',
    label: 'Customer inquiries',
    short: 'Inquiries',
    icon: 'inbox',
    group: 'Customers',
    permission: 'Requests.View',
  },
  {
    href: '/admin/alerts',
    label: 'Inquiry alerts',
    icon: 'bell',
    group: 'Customers',
    permission: 'Requests.View',
  },
  {
    href: '/admin/applications',
    label: 'Job applications',
    icon: 'note',
    group: 'Customers',
    permission: 'Applications.Manage',
  },
  {
    href: '/admin/website',
    label: 'Website pages',
    short: 'Website',
    icon: 'globe',
    group: 'Your website',
    permission: 'Content.Edit',
  },
  {
    href: '/admin/services',
    label: 'Services',
    icon: 'sparkle',
    group: 'Your website',
    permission: 'Content.Edit',
  },
  {
    href: '/admin/photos',
    label: 'Photos',
    icon: 'image',
    group: 'Your website',
    permission: 'Media.Manage',
  },
  {
    href: '/admin/gallery',
    label: 'Before & after',
    icon: 'layers',
    group: 'Your website',
    permission: 'Content.Edit',
  },
  {
    href: '/admin/reviews',
    label: 'Reviews',
    icon: 'star',
    group: 'Your website',
    permission: 'Content.Edit',
  },
  {
    href: '/admin/business',
    label: 'Business info',
    icon: 'gear',
    group: 'Your website',
    permission: 'Content.Edit',
  },
  {
    href: '/admin/changes',
    label: 'Changes & versions',
    icon: 'layers',
    group: 'Your website',
    permission: 'Content.Edit',
  },
  {
    href: '/admin/people',
    label: 'People',
    icon: 'key',
    group: 'System',
    permission: 'People.Manage',
  },
  {
    href: '/admin/activity',
    label: 'Activity log',
    icon: 'history',
    group: 'System',
    permission: 'Audit.View',
  },
  { href: '/admin/account', label: 'Account & security', icon: 'shield', group: 'You' },
  { href: '/admin/help', label: 'Help', icon: 'help', group: 'You' },
];

/** The phone tab bar: the most-used sections; everything else is under More. */
const TABS = ['/admin', '/admin/requests', '/admin/website'];

const isActive = (pathname: string, href: string) =>
  href === '/admin' ? pathname === '/admin' : pathname === href || pathname.startsWith(`${href}/`);

export function AdminShell({
  title,
  children,
  badges = {},
}: {
  title: string;
  children: ReactNode;
  badges?: Record<string, number>;
}) {
  return (
    <RequireSignIn>
      <Frame title={title} badges={badges}>
        {children}
      </Frame>
    </RequireSignIn>
  );
}

function Frame({
  title,
  children,
  badges,
}: {
  title: string;
  children: ReactNode;
  badges: Record<string, number>;
}) {
  const pathname = usePathname();
  const { session, signOut, can } = useSession();
  const [menu, setMenu] = useState(false);
  const live = useBadges(can('Requests.View'));
  const items = NAV.filter((n) => !n.permission || can(n.permission)).map((n) => ({
    ...n,
    badge: badges[n.href] ?? live[n.href],
  }));
  const tabs = items.filter((n) => TABS.includes(n.href));
  const groups = [...new Set(items.map((n) => n.group ?? ''))];
  const initials = (session?.user?.name ?? '?')
    .split(' ')
    .map((p) => p[0])
    .slice(0, 2)
    .join('');

  return (
    <div className={s.shell}>
      <nav className={s.side} aria-label="Main">
        <div className={s.sideBrand}>
          <Image src={logo} alt="Mop Boss" height={40} priority />
          <small>Command Center</small>
        </div>
        {groups.map((g) => (
          <div key={g || 'top'}>
            {g && <div className={s.navGroup}>{g}</div>}
            {items
              .filter((n) => (n.group ?? '') === g)
              .map((n) => (
                <Link
                  key={n.href}
                  href={n.href}
                  aria-current={isActive(pathname, n.href) ? 'page' : undefined}
                >
                  <Icon name={n.icon} />
                  <span>{n.label}</span>
                  {!!n.badge && (
                    <span className={s.badge} aria-label={`${n.badge} need attention`}>
                      {n.badge}
                    </span>
                  )}
                </Link>
              ))}
          </div>
        ))}
        <div className={s.me}>
          <span className={s.avatar} aria-hidden="true">
            {initials}
          </span>
          <div className={s.grow}>
            <b className={cx(s.small, s.ink)}>{session?.user?.name}</b>
            <div className={cx(s.tiny, s.muted)}>{session?.user?.roles.join(', ')}</div>
          </div>
          <button
            type="button"
            className={cx(s.iconBtn, s.iconBtnSm)}
            onClick={signOut}
            aria-label="Sign out"
          >
            <Icon name="logout" />
          </button>
        </div>
      </nav>

      <div className={s.main}>
        <header className={s.topbar}>
          <span className={s.topbarBrand}>
            <Image src={logo} alt="Mop Boss Command Center" height={30} />
          </span>
          <span className={s.grow} />
          <a className={cx(s.btn, s.sm, s.ghost)} href="/" target="_blank" rel="noopener">
            <Icon name="ext" size={18} />
            <span>View website</span>
          </a>
        </header>
        <main className={s.content} id="main" tabIndex={-1} aria-label={title}>
          {children}
        </main>
        <nav
          className={s.tabbar}
          aria-label="Main"
          style={{ ['--tabs' as string]: tabs.length + 1 }}
        >
          {tabs.map((t) => (
            <Link
              key={t.href}
              href={t.href}
              aria-current={isActive(pathname, t.href) ? 'page' : undefined}
            >
              <span className={s.tabIcon}>
                <Icon name={t.icon} size={24} />
              </span>
              {t.short ?? t.label}
              {!!t.badge && <span className={cx(s.badge, s.tabBadge)}>{t.badge}</span>}
            </Link>
          ))}
          <button
            type="button"
            onClick={() => setMenu(true)}
            aria-current={!tabs.some((t) => isActive(pathname, t.href)) ? 'page' : undefined}
            aria-haspopup="dialog"
          >
            <span className={s.tabIcon}>
              <Icon name="menu" size={24} />
            </span>
            More
          </button>
        </nav>
      </div>

      {menu && (
        <Sheet title="Menu" onClose={() => setMenu(false)}>
          <nav aria-label="All sections">
            <ul className={s.list}>
              {items.map((n) => (
                <li key={n.href}>
                  <Link
                    className={s.item}
                    href={n.href}
                    onClick={(e) => (guardLeave(e), setMenu(false))}
                    style={{ textDecoration: 'none', color: 'var(--ink)' }}
                  >
                    <Icon name={n.icon} size={22} />
                    <span className={s.grow}>{n.label}</span>
                    {!!n.badge && <span className={s.badge}>{n.badge}</span>}
                  </Link>
                </li>
              ))}
              <li>
                <button
                  type="button"
                  className={s.item}
                  onClick={signOut}
                  style={{ width: '100%', border: 0, background: 'none', cursor: 'pointer' }}
                >
                  <Icon name="logout" size={22} />
                  <span className={s.grow} style={{ textAlign: 'left' }}>
                    Sign out
                  </span>
                </button>
              </li>
            </ul>
          </nav>
        </Sheet>
      )}
    </div>
  );
}

/** New inquiries and alerts needing attention, for the menu badges. Refreshes on each page. */
function useBadges(enabled: boolean): Record<string, number> {
  const [counts, setCounts] = useState<Record<string, number>>({});
  const pathname = usePathname();
  useEffect(() => {
    if (!enabled) return;
    let alive = true;
    api<{ newCount: number; alerts: { failed: number } }>('/dashboard')
      .then(
        (d) =>
          alive && setCounts({ '/admin/requests': d.newCount, '/admin/alerts': d.alerts.failed }),
      )
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [enabled, pathname]);
  return counts;
}

/** Menu links ask before leaving an editor with unsaved changes. */
function guardLeave(e: React.MouseEvent) {
  if (!confirmLeave()) e.preventDefault();
}
