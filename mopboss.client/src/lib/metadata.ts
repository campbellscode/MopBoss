import type { Metadata } from 'next';
import { site } from '@/content/site';

type PageKey = 'services' | 'about' | 'gallery' | 'contact' | 'careers';

/** Title, description, canonical URL and Open Graph text for an inner page (published wording). */
export async function pageMetadata(page: PageKey, path: string): Promise<Metadata> {
  const { seo } = await site();
  const { title, description } = seo[page];
  return {
    title,
    description,
    alternates: { canonical: path },
    openGraph: {
      type: 'website',
      siteName: seo.siteName,
      locale: 'en_US',
      title: `${title} · ${seo.siteName}`,
      description,
      url: path,
    },
  };
}
