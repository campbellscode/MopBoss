import type { NextConfig } from 'next';
import { PHASE_PRODUCTION_BUILD } from 'next/constants';
import { adminHeaders, apiRewrites, deployProblems, securityHeaders } from './src/lib/deployGuard';

const nextConfig: NextConfig = {
  // Deployment builds (deployment/iis-dev) ask for a self-contained server: server.js plus
  // only the node_modules files it uses. Other builds (CI, browser tests) keep `next start`.
  output: process.env.MOPBOSS_NEXT_OUTPUT === 'standalone' ? 'standalone' : undefined,
  cacheComponents: true,
  partialPrefetching: true,
  poweredByHeader: false,
  images: {
    // AVIF first (smaller than WebP for the logo and badge artwork), WebP as fallback.
    formats: ['image/avif', 'image/webp'],
  },
  async headers() {
    // The CSP blocks the eval that the development server's hot reload needs, so the
    // security headers apply to production builds (`next build` + `next start`) only.
    // Command Center pages are private in every mode.
    const admin = [
      { source: '/admin', headers: adminHeaders },
      { source: '/admin/:path*', headers: adminHeaders },
    ];
    if (process.env.NODE_ENV !== 'production') return admin;
    return [{ source: '/:path*', headers: securityHeaders(process.env) }, ...admin];
  },
  async redirects() {
    // The online quote form became a contact page: old links and bookmarks still work.
    return [
      { source: '/quote', destination: '/contact', permanent: true },
      { source: '/quote/:path*', destination: '/contact', permanent: true },
    ];
  },
  async rewrites() {
    // Same-origin /api for the Command Center (see apiRoutingProblems in deployGuard.ts).
    return apiRewrites(process.env);
  },
};

// `next build` refuses to run unless the deployment is stated explicitly and safely
// (see src/lib/deployGuard.ts). `next dev` reads .env.development instead. `next typegen`
// loads the config in the build phase too but builds nothing, so it is not checked.
export default function config(phase: string): NextConfig {
  if (phase === PHASE_PRODUCTION_BUILD && !process.argv.includes('typegen')) {
    const problems = deployProblems(process.env);
    if (problems.length > 0) throw new Error(`Refusing to build:\n - ${problems.join('\n - ')}`);
  }
  return nextConfig;
}
