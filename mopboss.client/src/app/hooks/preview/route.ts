import { draftMode } from 'next/headers';
import { PREVIEW_PAGES } from '@/lib/siteHooks';

/**
 * Turns on Draft Mode for a signed-in editor and opens the page. The editor's own sign-in
 * cookie is checked with the API first; nobody else can switch it on.
 */
export async function GET(request: Request) {
  const url = new URL(request.url);
  const page = PREVIEW_PAGES.find((p) => p === url.searchParams.get('page')) ?? '/';
  const api = process.env.MOPBOSS_CONTENT_API?.trim().replace(/\/$/, '');
  const cookie = request.headers.get('cookie') ?? '';
  if (!api || !cookie) return new Response('Preview is not available.', { status: 404 });

  const res = await fetch(`${api}/api/admin/auth/session`, {
    headers: { cookie, accept: 'application/json' },
    cache: 'no-store',
    signal: AbortSignal.timeout(5000),
  }).catch(() => null);
  const session = res?.ok
    ? ((await res.json()) as { state: string; user?: { permissions?: string[] } | null })
    : null;
  if (session?.state !== 'signed-in' || !session.user?.permissions?.includes('Content.Edit'))
    return new Response('Sign in to the Command Center to preview.', { status: 403 });

  (await draftMode()).enable();
  return new Response(null, {
    status: 307,
    headers: { Location: page, 'Cache-Control': 'no-store', 'Referrer-Policy': 'no-referrer' },
  });
}
