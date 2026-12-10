import { draftMode } from 'next/headers';
import { PREVIEW_PAGES } from '@/lib/siteHooks';

/** Leaves the draft preview. */
export async function POST(request: Request) {
  (await draftMode()).disable();
  const form = await request.formData().catch(() => null);
  const page = PREVIEW_PAGES.find((p) => p === form?.get('page')) ?? '/';
  return new Response(null, {
    status: 303,
    headers: { Location: page, 'Cache-Control': 'no-store' },
  });
}
