import { describe, expect, it } from 'vitest';
import { loaderFor, mediaLoader } from './mediaLoader';

describe('media loader', () => {
  it('picks the smallest stored variant that is wide enough', () => {
    const load = mediaLoader(3000);
    expect(load({ src: '/media/abc', width: 400 })).toBe('/media/abc/480.webp');
    expect(load({ src: '/media/abc', width: 640 })).toBe('/media/abc/960.webp');
    expect(load({ src: '/media/abc', width: 3840 })).toBe('/media/abc/1600.webp');
  });

  it('uses the photo own width as the largest variant for smaller photos', () => {
    expect(mediaLoader(1200)({ src: '/media/abc', width: 1080 })).toBe('/media/abc/1200.webp');
    expect(mediaLoader(300)({ src: '/media/abc', width: 640 })).toBe('/media/abc/300.webp');
  });

  it('only applies to library photos', () => {
    expect(loaderFor('/media/abc', 1000)).toBeTypeOf('function');
    expect(loaderFor('/_next/static/media/demo.jpg', 1000)).toBeUndefined();
  });
});
