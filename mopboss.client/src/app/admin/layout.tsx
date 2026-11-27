import type { Metadata } from 'next';
import { Suspense } from 'react';
import { AdminRoot } from '@/components/admin/AdminRoot';

export const metadata: Metadata = {
  title: { default: 'Command Center', template: '%s · Mop Boss Command Center' },
  robots: {
    index: false,
    follow: false,
    nocache: true,
    googleBot: { index: false, follow: false },
  },
  referrer: 'no-referrer',
};

export default function AdminLayout({ children }: LayoutProps<'/admin'>) {
  // The admin reads the address (current page, request reference) in the browser, so it
  // renders inside Suspense; nothing private is ever prerendered.
  return (
    <Suspense fallback={null}>
      <AdminRoot>{children}</AdminRoot>
    </Suspense>
  );
}
