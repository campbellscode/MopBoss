import type { ReactNode } from 'react';
import { nav } from '@/content';
import { AnnouncementBar } from '@/components/content/AnnouncementBar';
import { PreviewBanner } from '@/components/content/PreviewBanner';
import { CompactFooter, FullFooter } from './SiteFooter';
import { SiteHeader } from './SiteHeader';
import { ThumbBar } from './ThumbBar';

export type PageKey = 'home' | 'services' | 'about' | 'gallery';

const PAGE_PATHS: Record<PageKey, string> = {
  home: '/',
  services: '/services',
  about: '/about',
  gallery: '/gallery',
};

/**
 * Skip link, header, main landmark and footer for the marketing pages.
 * The homepage gets the full footer and, at phone widths, the thumb bar.
 */
export function PageShell({ page, children }: { page: PageKey; children: ReactNode }) {
  const isHome = page === 'home';
  return (
    <div id="top" style={{ overflowX: 'clip' }}>
      <a className="skip-link" href="#main">
        {nav.skipLink}
      </a>
      <AnnouncementBar />
      <SiteHeader page={page} />
      <main id="main" tabIndex={-1}>
        {children}
      </main>
      {isHome ? <FullFooter /> : <CompactFooter />}
      {isHome ? <ThumbBar /> : null}
      <PreviewBanner page={PAGE_PATHS[page]} />
    </div>
  );
}
