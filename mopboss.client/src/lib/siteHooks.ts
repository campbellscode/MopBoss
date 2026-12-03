import { createHmac, timingSafeEqual } from 'node:crypto';

/** Pages an editor may preview (an allow-list, so the preview link can't redirect elsewhere). */
export const PREVIEW_PAGES = ['/', '/services', '/about', '/gallery', '/contact'] as const;

/** Verifies a request signed by MopBoss.Server with the shared secret within the last five minutes. */
export function verifySignature(
  secret: string | undefined,
  timestamp: string | null,
  signature: string | null,
  body: string,
  nowSeconds = Math.floor(Date.now() / 1000),
): boolean {
  if (!secret || secret.length < 32 || !timestamp || !signature || !/^\d+$/.test(timestamp))
    return false;
  if (Math.abs(nowSeconds - Number(timestamp)) > 300) return false;
  const expected = Buffer.from(
    'sha256=' + createHmac('sha256', secret).update(`${timestamp}.${body}`).digest('hex'),
  );
  const given = Buffer.from(signature);
  return expected.length === given.length && timingSafeEqual(expected, given);
}
