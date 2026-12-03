import { readFile } from 'node:fs/promises';
import { join } from 'node:path';

const dataUrl = async (file: string) =>
  `data:image/png;base64,${(await readFile(join(process.cwd(), 'src/assets/brand', file))).toString('base64')}`;

/** The logo as a data URL for next/og images. Read once, at build time. */
export const logoDataUrl = await dataUrl('mopboss-logo.png');

/** The logo on a transparent ground (PNG: next/og cannot read WebP), for the social preview. */
export const transparentLogoDataUrl = await dataUrl('mopboss-logo-transparent.png');
