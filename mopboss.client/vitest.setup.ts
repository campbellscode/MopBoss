import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { afterEach, vi } from 'vitest';

// Server-only Next.js APIs used by src/content/site.ts, outside a request in tests.
vi.mock('next/headers', () => ({ draftMode: async () => ({ isEnabled: false }) }));
vi.mock('next/cache', () => ({ cacheTag: () => {}, cacheLife: () => {}, revalidateTag: () => {} }));
// Never pick up a content snapshot left by a local dev server.
process.env.MOPBOSS_CONTENT_SNAPSHOT = 'nonexistent/mopboss-content-test.json';
delete process.env.MOPBOSS_CONTENT_API;

afterEach(() => {
  cleanup();
});
