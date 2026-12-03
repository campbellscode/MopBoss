import { afterEach, describe, expect, it, vi } from 'vitest';
import robots from './robots';

describe('robots.txt', () => {
  afterEach(() => vi.unstubAllEnvs());

  it.each(['development', 'preview', '', 'typo'])(
    'keeps every crawler out of a %s deployment',
    (env) => {
      vi.stubEnv('NEXT_PUBLIC_DEPLOY_ENV', env);
      const r = robots();
      expect(r.rules).toEqual({ userAgent: '*', disallow: '/' });
      expect(r.sitemap).toBeUndefined();
    },
  );

  it('lets crawlers index production, except private paths', () => {
    vi.stubEnv('NEXT_PUBLIC_DEPLOY_ENV', 'production');
    expect(robots().rules).toEqual({
      userAgent: '*',
      allow: '/',
      disallow: ['/admin', '/api/', '/hooks/'],
    });
  });
});
