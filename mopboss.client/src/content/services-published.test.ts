import { describe, expect, it } from 'vitest';
import { servicesFrom, type PublishedService } from './site';
import { services } from './services';

const item = (over: Partial<PublishedService>): PublishedService => ({
  key: 'deep',
  name: 'Deep Cleaning',
  offered: true,
  summary: 'Top-to-bottom detail.',
  tagline: '',
  description: '',
  goodFor: [],
  quoteHint: 'Every corner',
  icon: 'bucket',
  ground: 'blush',
  inclusions: [],
  pricing: '',
  ...over,
});
const docs = (items: PublishedService[]) => ({ services: { version: 1, body: { items } } });

describe('published services', () => {
  it('uses the built-in list until a list is published', () => {
    expect(servicesFrom({})).toEqual([...services]);
  });

  it('shows only offered services, in the published order', () => {
    const list = servicesFrom(
      docs([
        item({ key: 'specialty', name: 'Specialty Cleaning', icon: 'gem' }),
        item({ offered: false }),
      ]),
    );
    expect(list.map((s) => s.slug)).toEqual(['specialty']);
  });

  it('keeps short jump labels only while the name is unchanged, and fills empty copy', () => {
    const [same] = servicesFrom(docs([item({})]));
    expect(same.jumpLabel).toBe('Deep');
    expect(same.tagline).toBe('Top-to-bottom detail.');
    expect(same.inclusions).toBeNull();
    expect(same.pricing).toBeNull();

    const [renamed] = servicesFrom(
      docs([item({ name: 'Deep Clean Plus', inclusions: ['Baseboards'], pricing: 'From $200' })]),
    );
    expect(renamed.jumpLabel).toBe('Deep Clean Plus');
    expect(renamed.inclusions).toEqual(['Baseboards']);
    expect(renamed.pricing).toBe('From $200');
  });
});
