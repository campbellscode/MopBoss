import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Deployment } from '@/lib/deployment';
import {
  emptyApplication,
  submitApplication,
  toApplicationPayload,
  validateApplication,
  type ApplicationAnswers,
} from './form';

const valid: ApplicationAnswers = {
  ...emptyApplication(),
  name: ' Jordan Lee ',
  phone: '(513) 555-0142',
  preferredContact: 'Text',
  location: 'Mason',
  availability: 'Part-time',
  experience: '1 to 3 years',
  hasTransportation: 'no',
  about: '  Two years cleaning homes.  ',
};
const live = { mode: 'live', quoteApiUrl: 'https://api.mopboss.test' } as unknown as Deployment;
const KEY = '6f1c2b0e-3d4a-4b5c-8d9e-0f1a2b3c4d5e';

afterEach(() => vi.unstubAllGlobals());

describe('validateApplication', () => {
  it('accepts a complete application', () => {
    expect(validateApplication(valid)).toEqual({});
  });

  it('flags every missing answer, and an email when email is the chosen contact', () => {
    expect(Object.keys(validateApplication(emptyApplication()))).toEqual([
      'name',
      'phone',
      'preferredContact',
      'location',
      'availability',
      'experience',
      'hasTransportation',
      'about',
    ]);
    expect(validateApplication({ ...valid, preferredContact: 'Email' }).email).toBe('needed');
    expect(validateApplication({ ...valid, availability: 'Weekends' }).availability).toBe(
      'required',
    );
  });
});

describe('toApplicationPayload', () => {
  it('trims, sends transportation as a yes/no boolean and leaves out an empty email', () => {
    const payload = toApplicationPayload(valid, new Date('2026-12-10T12:00:00Z'));
    expect(payload).toMatchObject({
      name: 'Jordan Lee',
      hasTransportation: false,
      about: 'Two years cleaning homes.',
      submittedAt: '2026-12-10T12:00:00.000Z',
    });
    expect(Object.keys(payload)).not.toContain('email');
  });
});

describe('submitApplication', () => {
  const reply = (status: number, body: unknown = {}) =>
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response(JSON.stringify(body), { status })),
    );

  it('posts to the applications endpoint with the idempotency key and returns the reference', async () => {
    reply(202, { reference: 'AP-7K3Q9X' });
    const outcome = await submitApplication(toApplicationPayload(valid), KEY, live);
    expect(outcome).toEqual({ ok: true, mode: 'live', reference: 'AP-7K3Q9X' });
    const [url, init] = (fetch as unknown as ReturnType<typeof vi.fn>).mock.calls[0];
    expect(url).toBe('https://api.mopboss.test/api/applications');
    expect((init as RequestInit).headers).toMatchObject({ 'Idempotency-Key': KEY });
  });

  it('treats a malformed reply, a server error or a network error as uncertain', async () => {
    reply(202, { reference: 'MB-7K3Q9X' });
    expect(await submitApplication(toApplicationPayload(valid), KEY, live)).toEqual({
      ok: false,
      failure: 'uncertain',
    });
    reply(503);
    expect((await submitApplication(toApplicationPayload(valid), KEY, live)).ok).toBe(false);
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => Promise.reject(new Error('offline'))),
    );
    expect(await submitApplication(toApplicationPayload(valid), KEY, live)).toEqual({
      ok: false,
      failure: 'uncertain',
    });
  });

  it('maps 400, 422 and 429, and never sends without a live API', async () => {
    reply(400);
    expect(await submitApplication(toApplicationPayload(valid), KEY, live)).toEqual({
      ok: false,
      failure: 'invalid',
    });
    reply(422);
    expect((await submitApplication(toApplicationPayload(valid), KEY, live)) as unknown).toEqual({
      ok: false,
      failure: 'conflict',
    });
    reply(429);
    expect(await submitApplication(toApplicationPayload(valid), KEY, live)).toEqual({
      ok: false,
      failure: 'rate-limited',
    });
    expect(
      await submitApplication(toApplicationPayload(valid), KEY, { mode: 'unavailable' } as never),
    ).toEqual({ ok: false, failure: 'unavailable' });
  });
});
