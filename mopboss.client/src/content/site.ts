/**
 * The website's content: the typed defaults in this folder with Linda's published changes
 * applied. Server components call `await site()`.
 *
 * - Published content comes from MopBoss.Server (GET /api/content). It is cached and tagged
 *   "content": publishing tells the site to refresh (signed /hooks/revalidate), and a safety
 *   refresh runs every few minutes in case that message was missed.
 * - If the API can't be reached, the last content fetched successfully is used (a snapshot on
 *   disk), and failing that the defaults. The website never goes down because of content.
 * - In Draft Mode (enabled only for signed-in editors via /hooks/preview) drafts are read
 *   server-to-server with a signed request, so previews are exact and never cached.
 */
import { createHash, createHmac } from 'node:crypto';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { cacheLife, cacheTag } from 'next/cache';
import { draftMode } from 'next/headers';
import { cache } from 'react';
import type { Headline } from '@/components/ui/Type';
import { fieldsByPath, getPath, isFact, markerToHeadline, setPath, toE164 } from './editing';
import * as barrel from './index';
import { seo } from './seo';
import type { PhotoPair, Review } from './facts';
import { services as defaultServices, type Service } from './services';

const base = { ...barrel, seo };

export type Social = {
  facebook: string | null;
  instagram: string | null;
  google: string | null;
  nextdoor: string | null;
};
export type Announcement = { message: string; link: 'quote' | 'services' | 'none' };
export type ContentSource = 'published' | 'snapshot' | 'defaults' | 'draft';
type Documents = Record<string, { version: number; body: Record<string, unknown> }>;
type Loaded = { documents: Documents; source: ContentSource; announcement: Announcement | null };

export const CONTENT_TAG = 'content';
export const SAFETY_REFRESH_SECONDS = 300;

const contentApi = () => process.env.MOPBOSS_CONTENT_API?.trim().replace(/\/$/, '') || null;
/**
 * The last-known-good copy belongs to one content API: its file name carries a hash of the
 * API address, so a build never picks up content fetched from a different API (for example
 * a developer's local test database). Without a content API there is no snapshot at all.
 */
const snapshotFile = (): string | null => {
  const api = contentApi();
  if (!api) return null;
  const tag = createHash('sha256').update(api).digest('hex').slice(0, 12);
  const base =
    process.env.MOPBOSS_CONTENT_SNAPSHOT ||
    path.join(process.cwd(), '.next', 'cache', 'mopboss-content.json');
  return base.replace(/\.json$/, '') + `.${tag}.json`;
};

/** Signs a server-to-server request to the API (same scheme the API uses for refresh requests). */
export function sign(secret: string, timestamp: string, body: string): string {
  return 'sha256=' + createHmac('sha256', secret).update(`${timestamp}.${body}`).digest('hex');
}

async function fetchDocuments(preview: boolean): Promise<Documents> {
  const api = contentApi();
  if (!api) throw new Error('MOPBOSS_CONTENT_API is not set');
  const headers: Record<string, string> = { Accept: 'application/json' };
  if (preview) {
    const secret = process.env.MOPBOSS_SITE_SECRET;
    if (!secret) throw new Error('MOPBOSS_SITE_SECRET is not set');
    const ts = Math.floor(Date.now() / 1000).toString();
    headers['X-MB-Timestamp'] = ts;
    headers['X-MB-Signature'] = sign(secret, ts, '');
  }
  const res = await fetch(`${api}/api/content${preview ? '/preview' : ''}`, {
    headers,
    cache: 'no-store',
    signal: AbortSignal.timeout(3000),
  });
  if (!res.ok) throw new Error(`content API answered ${res.status}`);
  const feed = (await res.json()) as { documents: Documents; media?: Record<string, MediaInfo> };
  // Photo details travel with the documents (and the snapshot) under a key no document can use.
  return { ...feed.documents, [MEDIA]: { version: 0, body: feed.media ?? {} } };
}

const MEDIA = '$media';

/** A library photo as the content API describes it (only photos the documents use). */
export type MediaInfo = {
  src: string;
  width: number;
  height: number;
  alt: string;
  widths: number[];
};

type GalleryItem = { id: string; category: string; before: string; after: string; caption: string };
type ReviewItem = {
  id: string;
  quote: string;
  firstName: string;
  neighborhood: string;
  date: string;
  permission: boolean;
};

/** Published before-and-after pairs whose photos are available (null until there are any). */
export function galleryFrom(documents: Documents): PhotoPair[] | null {
  const items = (documents.gallery?.body as { items?: GalleryItem[] } | undefined)?.items;
  const media = (documents[MEDIA]?.body ?? {}) as Record<string, MediaInfo>;
  const photo = (m: MediaInfo) => ({ src: m.src, alt: m.alt, width: m.width, height: m.height });
  const pairs = (items ?? []).flatMap((i): PhotoPair[] => {
    const before = media[i.before];
    const after = media[i.after];
    if (!before || !after) return [];
    return [
      {
        category: i.category,
        caption: i.caption || undefined,
        before: photo(before),
        after: photo(after),
      },
    ];
  });
  return pairs.length ? pairs : null;
}

/** Published reviews the customer agreed to show (null until there are any). */
export function reviewsFrom(documents: Documents): Review[] | null {
  const items = (documents.testimonials?.body as { items?: ReviewItem[] } | undefined)?.items;
  const reviews = (items ?? [])
    .filter((r) => r.permission)
    .map((r): Review => ({
      quote: r.quote,
      firstName: r.firstName,
      neighborhood: r.neighborhood || undefined,
      date: r.date || undefined,
    }));
  return reviews.length ? reviews : null;
}

function activeAnnouncement(documents: Documents, now: number): Announcement | null {
  const items = (
    documents.announcements?.body as
      { items?: Array<Announcement & { startsAt: string; endsAt: string }> } | undefined
  )?.items;
  const live = items?.find((a) => Date.parse(a.startsAt) <= now && now < Date.parse(a.endsAt));
  return live ? { message: live.message, link: live.link } : null;
}

async function load(): Promise<Loaded> {
  'use cache';
  cacheTag(CONTENT_TAG);
  // expire = revalidate: pages then carry `s-maxage=300` and no `stale-while-revalidate`, so
  // browsers never show a visitor (or Linda, right after publishing) an old copy of a page
  // while refreshing it in the background. Outages are covered by the snapshot, not by
  // keeping stale pages around.
  cacheLife({ stale: 60, revalidate: SAFETY_REFRESH_SECONDS, expire: SAFETY_REFRESH_SECONDS });
  const { isEnabled: preview } = await draftMode();
  const now = Date.now();
  if (preview) {
    try {
      const documents = await fetchDocuments(true);
      return { documents, source: 'draft', announcement: activeAnnouncement(documents, now) };
    } catch {
      // Fall through to published content; the preview banner still shows.
    }
  }
  try {
    const documents = await fetchDocuments(false);
    if (!preview) await writeSnapshot(documents);
    return { documents, source: 'published', announcement: activeAnnouncement(documents, now) };
  } catch {
    const snapshot = await readSnapshot();
    if (snapshot)
      return {
        documents: snapshot,
        source: 'snapshot',
        announcement: activeAnnouncement(snapshot, now),
      };
    return { documents: {}, source: 'defaults', announcement: null };
  }
}

async function writeSnapshot(documents: Documents) {
  try {
    const file = snapshotFile();
    if (!file) return;
    await mkdir(/* turbopackIgnore: true */ path.dirname(file), { recursive: true });
    await writeFile(/* turbopackIgnore: true */ file, JSON.stringify(documents), 'utf8');
  } catch {
    // A read-only disk only loses the fallback copy, never the page.
  }
}

async function readSnapshot(): Promise<Documents | null> {
  const file = snapshotFile();
  if (!file) return null;
  try {
    return JSON.parse(await readFile(/* turbopackIgnore: true */ file, 'utf8')) as Documents;
  } catch {
    return null;
  }
}

const clone = <T>(v: T): T => structuredClone(v);

/** A service as stored in the published Services list (see ContentSchema.ValidateServices). */
export type PublishedService = {
  key: string;
  name: string;
  offered: boolean;
  summary: string;
  tagline: string;
  description: string;
  goodFor: string[];
  quoteHint: string;
  icon: Service['icon'];
  ground: Service['ground'];
  inclusions: string[];
  pricing: string;
};

/** The published list in the shape the pages use; the built-in list until one is published. */
export function servicesFrom(documents: Documents): Service[] {
  const items = (documents.services?.body as { items?: PublishedService[] } | undefined)?.items;
  if (!items?.length) return [...defaultServices];
  return items
    .filter((s) => s.offered)
    .map((s) => {
      const builtIn = defaultServices.find((d) => d.slug === s.key);
      return {
        slug: s.key,
        name: s.name,
        jumpLabel: builtIn && builtIn.name === s.name ? builtIn.jumpLabel : s.name,
        summary: s.summary,
        tagline: s.tagline || s.summary,
        description: s.description || s.summary,
        goodFor: s.goodFor,
        quoteHint: s.quoteHint,
        icon: s.icon,
        ground: s.ground,
        inclusions: s.inclusions.length ? s.inclusions : null,
        pricing: s.pricing || null,
        inclusionsPlaceholder: builtIn?.inclusionsPlaceholder ?? "[What's included — confirm]",
      };
    });
}

/** Applies the published (or previewed) documents onto fresh copies of the defaults. */
export function applyDocuments(documents: Documents) {
  const site = {
    ...base,
    business: clone(base.business) as typeof base.business & {
      address: typeof base.business.address;
    },
    linda: clone(base.linda),
    home: clone(base.home),
    aboutPage: clone(base.aboutPage),
    seo: clone(base.seo),
    social: { facebook: null, instagram: null, google: null, nextdoor: null } as Social,
  };
  const root = site as unknown as Record<string, unknown>;
  const fields: Record<string, string> = {};
  for (const doc of Object.values(documents))
    Object.assign(fields, (doc.body as { fields?: Record<string, string> }).fields ?? {});

  for (const [p, value] of Object.entries(fields)) {
    const def = fieldsByPath[p];
    if (!def || typeof value !== 'string') continue;
    if (p.startsWith('business.address') || p === 'business.addressVisibility') continue; // assembled below
    if (value === '') {
      if (isFact(p) && p !== 'business.phone.display') setPath(root, p, null);
      continue; // empty page copy keeps the original wording
    }
    setPath(
      root,
      p,
      def.type === 'heading' ? markerToHeadline(value, getPath(base, p) as Headline) : value,
    );
  }

  const visibility = fields['business.addressVisibility'] ?? 'none';
  const city = fields['business.address.addressLocality'];
  const region = fields['business.address.addressRegion'];
  site.business.address =
    visibility === 'none' || !city || !region
      ? null
      : visibility === 'city'
        ? { addressLocality: city, addressRegion: region }
        : {
            addressLocality: city,
            addressRegion: region,
            streetAddress: fields['business.address.streetAddress'] || undefined,
            postalCode: fields['business.address.postalCode'] || undefined,
          };

  const phone = site.business.phone.display;
  site.business.phone = { display: phone, e164: toE164(phone) };
  return {
    ...site,
    services: servicesFrom(documents),
    photoPairs: galleryFrom(documents) ?? base.photoPairs,
    reviews: reviewsFrom(documents) ?? base.reviews,
    telHref: `tel:${site.business.phone.e164}`,
    ctaCall: `or call ${phone}`,
    callLinda: `Call ${phone}`,
  };
}

export type Site = ReturnType<typeof applyDocuments> & {
  announcement: Announcement | null;
  source: ContentSource;
};

/** Everything the public pages show, with published changes applied. One load per request. */
export const site = cache(async (): Promise<Site> => {
  const loaded = await load();
  return {
    ...applyDocuments(loaded.documents),
    announcement: loaded.announcement,
    source: loaded.source,
  };
});
