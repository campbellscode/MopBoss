import type { ImageLoader } from 'next/image';

/** Widths MopBoss.Server stores for every photo (MediaLimits.Widths). */
export const MEDIA_WIDTHS = [480, 960, 1600] as const;

/**
 * Next/Image loader for library photos (/media/{id}): picks the smallest stored WebP variant
 * at least as wide as requested. A photo narrower than a size keeps its own width as the
 * largest variant, so the original width is needed to know what exists.
 */
export const mediaLoader =
  (originalWidth: number): ImageLoader =>
  ({ src, width }) => {
    const stored = [
      ...MEDIA_WIDTHS.filter((w) => w < originalWidth),
      Math.min(originalWidth, MEDIA_WIDTHS[MEDIA_WIDTHS.length - 1]),
    ];
    const pick = stored.find((w) => w >= width) ?? stored[stored.length - 1];
    return `${src}/${pick}.webp`;
  };

/** Library photos use the loader above; anything else keeps Next's default handling. */
export const loaderFor = (src: string, originalWidth: number) =>
  src.startsWith('/media/') ? mediaLoader(originalWidth) : undefined;
