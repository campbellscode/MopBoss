'use client';

import Link from 'next/link';
import { AdminShell } from '@/components/admin/AdminShell';
import { useSession } from '@/components/admin/session';
import { PageHead, cx, s } from '@/components/admin/ui';

export default function AdminHome() {
  return (
    <AdminShell title="Home">
      <Welcome />
    </AdminShell>
  );
}

function Welcome() {
  const { session } = useSession();
  return (
    <>
      <PageHead
        title={
          <>
            Hello, <span className={s.accent}>{session?.user?.name.split(' ')[0]}</span>
          </>
        }
      />
      <section className={cx(s.card, s.pad)}>
        <p>You&apos;re signed in with two-step sign-in.</p>
        <Link className={cx(s.btn, s.sm)} href="/admin/account" style={{ marginTop: 12 }}>
          Account &amp; security
        </Link>
      </section>
    </>
  );
}
