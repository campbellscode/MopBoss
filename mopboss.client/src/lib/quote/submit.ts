import { deployment, type Deployment } from '@/lib/deployment';
import type { QuoteAnswers, SubmitFailure, SubmitResult } from './machine';

/**
 * The single seam between the quote form and wherever requests end up.
 *
 * - live: a valid NEXT_PUBLIC_QUOTE_API_URL. Requests go to MopBoss.Server, which
 *   stores them and queues Linda's email.
 * - demo: only with an explicit NEXT_PUBLIC_QUOTE_MODE=demo outside production.
 *   Nothing is sent, and the confirmation says so.
 * - unavailable: anything else (missing, invalid or unsafe settings). The build guard
 *   in next.config.ts normally stops such a build; if one slips through, the form tells
 *   visitors to phone Linda instead of pretending to send.
 */

export type QuoteRequestPayload = {
  /** The service's name as the visitor saw it (the server stores the current name). */
  service: string;
  /** The service's stable id; the server checks it against what's offered now. */
  serviceKey: string;
  property: string;
  bedrooms: number;
  bathrooms: number;
  squareFeet: string;
  frequency: string;
  contact: {
    name: string;
    phone?: string;
    email?: string;
    zip?: string;
  };
  notes?: string;
  /** Honeypot value. The API silently drops requests where it is non-empty. */
  website: string;
  /** ISO timestamp of when the visitor pressed send (informational). */
  submittedAt: string;
};

/** A service as the API lists it when the chosen one is no longer offered. */
export type OfferedService = { key: string; name: string; hint: string };

export type SubmitOutcome =
  | { ok: true; result: SubmitResult }
  | { ok: false; failure: SubmitFailure; services?: OfferedService[] };

export type QuoteAdapter = (
  payload: QuoteRequestPayload,
  idempotencyKey: string,
) => Promise<SubmitOutcome>;

/** How long to wait for the API before treating the outcome as uncertain. */
export const SUBMIT_TIMEOUT_MS = 15_000;

const REFERENCE = /^MB-[0-9A-Z]{6,9}$/;

const optional = (v: string) => (v.trim() ? v.trim() : undefined);

/** `a.service` holds the service id; `serviceName` is the name shown for it. */
export function toPayload(
  a: QuoteAnswers,
  now: Date = new Date(),
  serviceName: string = a.service,
): QuoteRequestPayload {
  return {
    service: serviceName,
    serviceKey: a.service,
    property: a.property,
    bedrooms: a.beds,
    bathrooms: a.baths,
    squareFeet: a.size,
    frequency: a.frequency,
    contact: {
      name: a.name.trim(),
      phone: optional(a.phone),
      email: optional(a.email),
      zip: optional(a.zip),
    },
    notes: optional(a.notes),
    website: a.website,
    submittedAt: now.toISOString(),
  };
}

/** Demo stand-in: waits briefly so the sending state is visible, then reports demo. Sends nothing. */
export const demoAdapter: QuoteAdapter = async () => {
  await new Promise((resolve) => setTimeout(resolve, 600));
  return { ok: true, result: { mode: 'demo' } };
};

/** Production build with no API configured: never pretend. */
export const unavailableAdapter: QuoteAdapter = async () => ({ ok: false, failure: 'unavailable' });

/**
 * Posts to MopBoss.Server. 202 (stored) and 200 (a replay of the same request) both
 * carry the reference. Anything that leaves the outcome unknown (network error,
 * timeout, 5xx, a malformed reply) is "uncertain": retrying with the same key is safe.
 * The timeout covers the whole exchange, including reading the reply body.
 */
export const httpAdapter =
  (baseUrl: string, timeoutMs = SUBMIT_TIMEOUT_MS): QuoteAdapter =>
  async (payload, idempotencyKey) => {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), timeoutMs);
    // Rejects when the deadline passes, so a reply whose body stalls cannot hang the form.
    const deadline = new Promise<never>((_, reject) =>
      controller.signal.addEventListener('abort', () => reject(new Error('timeout')), {
        once: true,
      }),
    );
    deadline.catch(() => {}); // raced below; never an unhandled rejection
    try {
      let response: Response;
      try {
        response = await Promise.race([
          fetch(`${baseUrl}/api/quote`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
            body: JSON.stringify(payload),
            signal: controller.signal,
            credentials: 'omit',
          }),
          deadline,
        ]);
      } catch {
        return { ok: false, failure: 'uncertain' };
      }

      if (response.status === 200 || response.status === 202) {
        const data = (await Promise.race([response.json(), deadline]).catch(() => null)) as {
          reference?: unknown;
        } | null;
        return typeof data?.reference === 'string' && REFERENCE.test(data.reference)
          ? { ok: true, result: { mode: 'live', reference: data.reference } }
          : { ok: false, failure: 'uncertain' };
      }
      if (response.status === 429) return { ok: false, failure: 'rate-limited' };
      if (response.status === 409) {
        const problem = (await Promise.race([response.json(), deadline]).catch(() => null)) as {
          code?: unknown;
          services?: unknown;
        } | null;
        if (problem?.code === 'service-unavailable')
          return { ok: false, failure: 'service-unavailable', services: offered(problem.services) };
        return { ok: false, failure: 'invalid' };
      }
      if (response.status === 422) return { ok: false, failure: 'conflict' };
      if (response.status >= 500) return { ok: false, failure: 'uncertain' };
      return { ok: false, failure: 'invalid' };
    } finally {
      clearTimeout(timer);
      controller.abort(); // release any body left unread
    }
  };

/** The current list from a 409, kept only if well formed (never trusted to be anything else). */
function offered(value: unknown): OfferedService[] | undefined {
  if (!Array.isArray(value)) return undefined;
  const list = value.filter(
    (s): s is OfferedService =>
      typeof s?.key === 'string' && typeof s?.name === 'string' && typeof s?.hint === 'string',
  );
  return list.length ? list.slice(0, 12) : undefined;
}

/** True while requests go nowhere; drives the demo wording on the confirmation. */
export const isDemoSubmission = deployment.mode === 'demo';

/** The adapter for a resolved deployment: live, demo, or an honest "unavailable". */
export function adapterFor(resolved: Deployment = deployment): QuoteAdapter {
  if (resolved.mode === 'live' && resolved.quoteApiUrl) return httpAdapter(resolved.quoteApiUrl);
  return resolved.mode === 'demo' ? demoAdapter : unavailableAdapter;
}

/**
 * Submit a quote request. The honeypot value travels with the payload; the API drops
 * bot submissions while answering like a success. Adapter exceptions become "uncertain".
 */
export async function submitQuoteRequest(
  payload: QuoteRequestPayload,
  idempotencyKey: string,
  adapter: QuoteAdapter = adapterFor(),
): Promise<SubmitOutcome> {
  try {
    return await adapter(payload, idempotencyKey);
  } catch {
    return { ok: false, failure: 'uncertain' };
  }
}
