import type { MetadataRoute } from 'next';
import { siteUrl } from '@/content/seo';

export default function robots(): MetadataRoute.Robots {
  // Only the production site may be indexed. Development and preview sites (for example
  // dev.mopboss513.com) ask every crawler to stay out; their reverse proxy also sends
  // X-Robots-Tag: noindex.
  if (process.env.NEXT_PUBLIC_DEPLOY_ENV !== 'production')
    return { rules: { userAgent: '*', disallow: '/' } };
  return {
    rules: { userAgent: '*', allow: '/', disallow: ['/admin', '/api/', '/hooks/'] },
    sitemap: `${siteUrl}/sitemap.xml`,
    host: siteUrl,
  };
}
