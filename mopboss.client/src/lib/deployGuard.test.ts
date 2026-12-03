import { describe, expect, it } from 'vitest';
import {
  apiRewrites,
  apiRoutingProblems,
  contentSecurityPolicy,
  deployProblems,
  resolveDeployment,
  securityHeaders,
} from './deployGuard';

const production = {
  NEXT_PUBLIC_DEPLOY_ENV: 'production',
  NEXT_PUBLIC_QUOTE_API_URL: 'https://api.example.test',
  NEXT_PUBLIC_SITE_URL: 'https://www.example.test',
  MOPBOSS_API_ROUTING: 'reverse-proxy',
};
const preview = {
  NEXT_PUBLIC_DEPLOY_ENV: 'preview',
  NEXT_PUBLIC_QUOTE_API_URL: 'http://127.0.0.1:5999',
  NEXT_PUBLIC_SITE_URL: 'http://127.0.0.1:3100',
};
const demo = { NEXT_PUBLIC_DEPLOY_ENV: 'development', NEXT_PUBLIC_QUOTE_MODE: 'demo' };

describe('build guard', () => {
  it('accepts complete production, preview, development and explicit demo builds', () => {
    expect(deployProblems(production)).toEqual([]);
    expect(deployProblems(preview)).toEqual([]);
    expect(deployProblems({ ...preview, NEXT_PUBLIC_DEPLOY_ENV: 'development' })).toEqual([]);
    expect(deployProblems(demo)).toEqual([]);
    expect(deployProblems({ ...demo, NEXT_PUBLIC_DEPLOY_ENV: 'preview' })).toEqual([]);
  });

  it('fails closed when the deployment is missing or misspelt', () => {
    expect(deployProblems({})).toEqual([expect.stringContaining('must be set')]);
    expect(deployProblems({ ...production, NEXT_PUBLIC_DEPLOY_ENV: 'prod' })).toEqual([
      expect.stringContaining('got "prod"'),
    ]);
    expect(deployProblems({ ...production, NEXT_PUBLIC_DEPLOY_ENV: 'Production' })).toHaveLength(1);
  });

  it('never silently becomes a demo', () => {
    // No API URL and no explicit demo: refused in every environment.
    for (const env of ['development', 'preview', 'production'])
      expect(
        deployProblems({
          NEXT_PUBLIC_DEPLOY_ENV: env,
          NEXT_PUBLIC_SITE_URL: 'https://a.test',
          MOPBOSS_API_ROUTING: 'reverse-proxy',
        }),
      ).toEqual([expect.stringContaining('NEXT_PUBLIC_QUOTE_API_URL is not set')]);
    expect(
      deployProblems({
        ...production,
        NEXT_PUBLIC_QUOTE_MODE: 'demo',
        NEXT_PUBLIC_QUOTE_API_URL: '',
      }),
    ).toEqual([expect.stringContaining('not allowed in production')]);
    expect(deployProblems({ ...demo, NEXT_PUBLIC_QUOTE_API_URL: 'http://localhost:5000' })).toEqual(
      [expect.stringContaining('must not be combined')],
    );
    expect(deployProblems({ ...preview, NEXT_PUBLIC_QUOTE_MODE: 'offline' })).toEqual([
      expect.stringContaining('must be live or demo'),
    ]);
  });

  it('refuses unsafe production URLs and audit mode', () => {
    const bad = (patch: Record<string, string>) => deployProblems({ ...production, ...patch });
    expect(bad({ NEXT_PUBLIC_QUOTE_API_URL: 'http://api.example.test' })).toHaveLength(1);
    expect(bad({ NEXT_PUBLIC_QUOTE_API_URL: 'https://localhost:7001' })).toHaveLength(1);
    expect(bad({ NEXT_PUBLIC_QUOTE_API_URL: 'https://127.0.0.1' })).toHaveLength(1);
    expect(bad({ NEXT_PUBLIC_QUOTE_API_URL: 'https://api.localhost' })).toHaveLength(1);
    expect(bad({ NEXT_PUBLIC_QUOTE_API_URL: 'https://user:pw@api.example.test' })).toHaveLength(1);
    expect(bad({ NEXT_PUBLIC_QUOTE_API_URL: 'not a url' })).toHaveLength(1);
    expect(bad({ NEXT_PUBLIC_QUOTE_API_URL: 'ftp://api.example.test' })).toHaveLength(1);
    expect(bad({ NEXT_PUBLIC_SITE_URL: 'http://localhost:3000' })).toHaveLength(1);
    expect(bad({ NEXT_PUBLIC_SITE_URL: '' })).toHaveLength(1);
    expect(bad({ NEXT_PUBLIC_CONTENT_AUDIT: '1' })).toHaveLength(1);
  });

  it('allows plain http in preview only for a loopback test API', () => {
    expect(
      deployProblems({ ...preview, NEXT_PUBLIC_QUOTE_API_URL: 'http://api.example.test' }),
    ).toEqual([expect.stringContaining('https in preview')]);
    expect(
      deployProblems({ ...preview, NEXT_PUBLIC_QUOTE_API_URL: 'https://api.example.test' }),
    ).toEqual([]);
  });
});

describe('same-origin /api for the Command Center', () => {
  it('production must say how /api reaches the API', () => {
    expect(apiRoutingProblems({}, 'production')).toEqual([
      expect.stringContaining('MOPBOSS_API_ROUTING must be'),
    ]);
    expect(apiRoutingProblems({}, 'development')).toEqual([]);
    expect(apiRoutingProblems({ MOPBOSS_API_ROUTING: 'reverse-proxy' }, 'production')).toEqual([]);
    expect(
      apiRoutingProblems(
        { MOPBOSS_API_ROUTING: 'next-proxy', MOPBOSS_API_PROXY_TARGET: 'http://127.0.0.1:5096' },
        'production',
      ),
    ).toEqual([]);
  });

  it('refuses ambiguous or unsafe forwarding targets', () => {
    const bad = (e: Record<string, string>) => apiRoutingProblems(e, 'production');
    expect(bad({ MOPBOSS_API_ROUTING: 'next-proxy' })).toHaveLength(1);
    expect(
      bad({ MOPBOSS_API_ROUTING: 'next-proxy', MOPBOSS_API_PROXY_TARGET: 'http://api:8080/api' }),
    ).toHaveLength(1);
    expect(
      bad({ MOPBOSS_API_ROUTING: 'next-proxy', MOPBOSS_API_PROXY_TARGET: 'http://u:p@api:8080' }),
    ).toHaveLength(1);
    expect(
      bad({ MOPBOSS_API_ROUTING: 'next-proxy', MOPBOSS_API_PROXY_TARGET: 'ftp://api' }),
    ).toHaveLength(1);
    expect(
      bad({ MOPBOSS_API_ROUTING: 'reverse-proxy', MOPBOSS_API_PROXY_TARGET: 'http://api:8080' }),
    ).toHaveLength(1);
    expect(bad({ MOPBOSS_API_ROUTING: 'proxy' })).toHaveLength(1);
    expect(
      apiRoutingProblems({ MOPBOSS_API_PROXY_TARGET: 'http://api:8080' }, 'development'),
    ).toHaveLength(1);
  });

  it('forwards /api and /media only in next-proxy mode', () => {
    expect(
      apiRewrites({
        MOPBOSS_API_ROUTING: 'next-proxy',
        MOPBOSS_API_PROXY_TARGET: 'http://127.0.0.1:5096/',
      }),
    ).toEqual([
      { source: '/api/:path*', destination: 'http://127.0.0.1:5096/api/:path*' },
      { source: '/media/:path*', destination: 'http://127.0.0.1:5096/media/:path*' },
    ]);
    expect(apiRewrites({ MOPBOSS_API_ROUTING: 'reverse-proxy' })).toEqual([]);
    expect(apiRewrites({})).toEqual([]);
  });
});

describe('runtime resolution', () => {
  it('uses the API origin when the settings are valid', () => {
    expect(
      resolveDeployment({ ...production, NEXT_PUBLIC_QUOTE_API_URL: 'https://api.example.test/' }),
    ).toEqual({ env: 'production', mode: 'live', quoteApiUrl: 'https://api.example.test' });
  });

  it('is demo only when asked for explicitly, outside production', () => {
    expect(resolveDeployment(demo).mode).toBe('demo');
    expect(resolveDeployment({ ...demo, NEXT_PUBLIC_DEPLOY_ENV: 'production' }).mode).toBe(
      'unavailable',
    );
  });

  it('fails closed on anything missing, misspelt or unsafe', () => {
    expect(resolveDeployment({})).toEqual({ env: null, mode: 'unavailable', quoteApiUrl: null });
    expect(resolveDeployment({ ...production, NEXT_PUBLIC_DEPLOY_ENV: undefined }).mode).toBe(
      'unavailable',
    );
    expect(resolveDeployment({ NEXT_PUBLIC_DEPLOY_ENV: 'development' }).mode).toBe('unavailable');
    expect(
      resolveDeployment({ ...production, NEXT_PUBLIC_QUOTE_API_URL: 'http://localhost:5000' }).mode,
    ).toBe('unavailable');
    expect(resolveDeployment({ ...preview, NEXT_PUBLIC_QUOTE_MODE: 'offline' }).mode).toBe(
      'unavailable',
    );
  });
});

describe('security headers', () => {
  it('allows the quote API in connect-src and blocks framing and plugins', () => {
    const csp = contentSecurityPolicy(production);
    expect(csp).toContain("connect-src 'self' https://api.example.test;");
    expect(csp).toContain("frame-ancestors 'none'");
    expect(csp).toContain("object-src 'none'");
    expect(csp).toContain('upgrade-insecure-requests');
  });

  it('allows the loopback test API in a preview build, and nothing extra in demo', () => {
    expect(contentSecurityPolicy(preview)).toContain("connect-src 'self' http://127.0.0.1:5999;");
    expect(contentSecurityPolicy(demo)).toContain("connect-src 'self';");
  });

  it('adds HSTS only for production', () => {
    const hsts = securityHeaders(production).find((h) => h.key === 'Strict-Transport-Security');
    expect(hsts?.value).toBe('max-age=31536000'); // no includeSubDomains for now
    expect(securityHeaders({}).map((h) => h.key)).not.toContain('Strict-Transport-Security');
  });

  it('tells crawlers not to index anything but production', () => {
    const robots = (e: Record<string, string>) =>
      securityHeaders(e).find((h) => h.key === 'X-Robots-Tag')?.value;
    expect(robots(production)).toBeUndefined();
    expect(robots({ NEXT_PUBLIC_DEPLOY_ENV: 'development' })).toBe('noindex, nofollow, noarchive');
    expect(robots({ NEXT_PUBLIC_DEPLOY_ENV: 'preview' })).toContain('noindex');
    expect(robots({})).toContain('noindex');
  });
});
