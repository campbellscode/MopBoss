import { describe, expect, it } from 'vitest';
import { galleryFrom, reviewsFrom } from './site';

const media = {
  b1: {
    src: '/media/b1',
    width: 1600,
    height: 1200,
    alt: 'Messy counter',
    widths: [480, 960, 1600],
  },
  a1: {
    src: '/media/a1',
    width: 1600,
    height: 1200,
    alt: 'Clean counter',
    widths: [480, 960, 1600],
  },
};
const docs = (gallery: unknown[], reviews: unknown[] = []) => ({
  gallery: { version: 1, body: { items: gallery } },
  testimonials: { version: 1, body: { items: reviews } },
  $media: { version: 0, body: media },
});

describe('published gallery and reviews', () => {
  it('builds photo pairs from library photos, skipping any that are unavailable', () => {
    const pairs = galleryFrom(
      docs([
        { id: '1', category: 'Kitchens', before: 'b1', after: 'a1', caption: 'Deep clean' },
        { id: '2', category: 'Bathrooms', before: 'b1', after: 'gone', caption: '' },
      ]),
    );
    expect(pairs).toEqual([
      {
        category: 'Kitchens',
        caption: 'Deep clean',
        before: { src: '/media/b1', alt: 'Messy counter', width: 1600, height: 1200 },
        after: { src: '/media/a1', alt: 'Clean counter', width: 1600, height: 1200 },
      },
    ]);
    expect(galleryFrom(docs([]))).toBeNull();
  });

  it('shows only reviews the customer agreed to', () => {
    const reviews = reviewsFrom(
      docs(
        [],
        [
          {
            id: '1',
            quote: 'Spotless',
            firstName: 'Dana',
            neighborhood: '',
            date: 'May 2026',
            permission: true,
          },
          {
            id: '2',
            quote: 'Wow',
            firstName: 'Sam',
            neighborhood: '',
            date: '',
            permission: false,
          },
        ],
      ),
    );
    expect(reviews).toEqual([
      { quote: 'Spotless', firstName: 'Dana', neighborhood: undefined, date: 'May 2026' },
    ]);
  });
});
