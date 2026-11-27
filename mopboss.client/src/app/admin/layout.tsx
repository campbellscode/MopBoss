import type { Metadata } from 'next';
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
  return <AdminRoot>{children}</AdminRoot>;
}
