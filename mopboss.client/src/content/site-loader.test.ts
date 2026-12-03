import { mkdtempSync, readdirSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { site } from './site';

const API = 'http://content-api.test:5096';
const published = {
  documents: {
    home: { version: 3, body: { fields: { 'home.hero.accent': 'We shine' } } },
    seo: { version: 1, body: { fields: { 'seo.home.title': 'Published title' } } },
  },
  media: {},
};

let dir: string;
beforeEach(() => {
  dir = mkdtempSync(path.join(tmpdir(), 'mb-snapshot-'));
  process.env.MOPBOSS_CONTENT_SNAPSHOT = path.join(dir, 'content.json');
  process.env.MOPBOSS_CONTENT_API = API;
});
afterEach(() => {
  vi.unstubAllGlobals();
  delete process.env.MOPBOSS_CONTENT_API;
  process.env.MOPBOSS_CONTENT_SNAPSHOT = 'nonexistent/mopboss-content-test.json';
});

const apiUp = () =>
  vi.stubGlobal(
    'fetch',
    vi.fn().mockResolvedValue(new Response(JSON.stringify(published), { status: 200 })),
  );
const apiDown = () =>
  vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('fetch failed')));

describe('website content loading', () => {
  it('uses published content and refreshes its search titles from it', async () => {
    apiUp();
    const s = await site();
    expect(s.source).toBe('published');
    expect(s.seo.home.title).toBe('Published title');
    expect(fetch).toHaveBeenCalledWith(`${API}/api/content`, expect.anything());
  });

  it('keeps showing the last content it fetched when the API is down', async () => {
    apiUp();
    await site(); // writes the last-known-good copy
    apiDown();
    const s = await site();
    expect(s.source).toBe('snapshot');
    expect(s.seo.home.title).toBe('Published title');
  });

  it('starts with the built-in wording when the API is down and nothing was saved (cold start)', async () => {
    apiDown();
    const s = await site();
    expect(s.source).toBe('defaults');
    expect(s.seo.home.title).not.toBe('Published title');
  });

  it("never uses a copy saved from a different content API (e.g. a developer's local data)", async () => {
    apiUp();
    await site();
    expect(readdirSync(dir)).toHaveLength(1);
    process.env.MOPBOSS_CONTENT_API = 'http://another-api.test:5096';
    apiDown();
    expect((await site()).source).toBe('defaults');
  });

  it('without a content API, uses the built-in wording and ignores any saved copy', async () => {
    writeFileSync(path.join(dir, 'content.json'), JSON.stringify(published.documents));
    delete process.env.MOPBOSS_CONTENT_API;
    const fetchSpy = vi.fn();
    vi.stubGlobal('fetch', fetchSpy);
    const s = await site();
    expect(s.source).toBe('defaults');
    expect(fetchSpy).not.toHaveBeenCalled();
  });
});
