import { revalidateTag } from 'next/cache';
import { CONTENT_TAG } from '@/content/site';
import { verifySignature } from '@/lib/siteHooks';

/**
 * Called by MopBoss.Server right after Linda publishes. Signed with the shared secret and
 * time-limited; anything else gets 404. Expires the cached content so the next visitor gets
 * the new version (no stale page in between).
 */
export async function POST(request: Request) {
  const body = await request.text();
  if (
    body.length > 4096 ||
    !verifySignature(
      process.env.MOPBOSS_SITE_SECRET,
      request.headers.get('x-mb-timestamp'),
      request.headers.get('x-mb-signature'),
      body,
    )
  )
    return new Response(null, { status: 404 });
  revalidateTag(CONTENT_TAG, { expire: 0 });
  return new Response(null, { status: 204, headers: { 'Cache-Control': 'no-store' } });
}
