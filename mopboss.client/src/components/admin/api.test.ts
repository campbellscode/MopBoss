import { afterEach, describe, expect, it, vi } from 'vitest';
import { api, ApiError, onAuthLost, resetCsrf } from './api';
import { safeNext } from './auth/AuthScreens';

const json = (status: number, body: unknown, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json', ...headers },
  });

afterEach(() => {
  vi.unstubAllGlobals();
  resetCsrf();
});

describe('admin api client', () => {
  it('sends the antiforgery token on changes, same-origin, and never on reads', async () => {
    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce(json(200, { token: 'T1' }))
      .mockResolvedValueOnce(json(200, { ok: true }))
      .mockResolvedValueOnce(json(200, { state: 'signed-in' }));
    vi.stubGlobal('fetch', fetchMock);
    await api('/requests/MB-1/notes', { method: 'POST', body: { text: 'hi' } });
    await api('/auth/session');
    const [, change] = fetchMock.mock.calls[1];
    expect(change.headers['X-MB-CSRF']).toBe('T1');
    expect(change.credentials).toBe('same-origin');
    expect(fetchMock.mock.calls[2][1].headers['X-MB-CSRF']).toBeUndefined();
  });

  it('passes on the "not set up" message from reads and from the token request', async () => {
    const notSetUp = { code: 'admin-unavailable', detail: "The Command Center isn't set up yet." };
    vi.stubGlobal(
      'fetch',
      vi.fn().mockImplementation(async () => json(503, notSetUp, { 'Retry-After': '30' })),
    );
    await expect(api('/auth/session')).rejects.toMatchObject({
      status: 503,
      code: 'admin-unavailable',
      detail: notSetUp.detail,
      retryAfterSeconds: 30,
    });
    await expect(api('/auth/sign-in', { method: 'POST', body: {} })).rejects.toMatchObject({
      status: 503,
      code: 'admin-unavailable',
      detail: notSetUp.detail,
    });
  });

  it('refreshes an expired token once and retries', async () => {
    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce(json(200, { token: 'OLD' }))
      .mockResolvedValueOnce(json(400, { code: 'csrf', detail: 'refresh' }))
      .mockResolvedValueOnce(json(200, { token: 'NEW' }))
      .mockResolvedValueOnce(json(200, { ok: true }));
    vi.stubGlobal('fetch', fetchMock);
    await expect(api('/x', { method: 'POST', body: {} })).resolves.toEqual({ ok: true });
    expect(fetchMock.mock.calls[3][1].headers['X-MB-CSRF']).toBe('NEW');
  });

  it('turns failures into plain messages and reports a lost session', async () => {
    const lost = vi.fn();
    const off = onAuthLost(lost);
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(json(401, {})));
    await expect(api('/requests')).rejects.toMatchObject({
      status: 401,
      detail: expect.stringContaining('signed out'),
    });
    expect(lost).toHaveBeenCalled();
    off();

    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(json(429, {}, { 'Retry-After': '120' })));
    const err = (await api('/auth/session').catch((e) => e)) as ApiError;
    expect(err.retryAfterSeconds).toBe(120);

    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('offline')));
    await expect(api('/requests')).rejects.toMatchObject({ status: 0 });
  });
});

describe('sign-in destination', () => {
  it('only ever returns to a Command Center page', () => {
    expect(safeNext('/admin/requests/MB-1')).toBe('/admin/requests/MB-1');
    expect(safeNext('https://evil.example/admin')).toBe('/admin');
    expect(safeNext('//evil.example/admin')).toBe('/admin');
    expect(safeNext('/\evil.example')).toBe('/admin');
    expect(safeNext('/services')).toBe('/admin');
    expect(safeNext(null)).toBe('/admin');
  });
});
