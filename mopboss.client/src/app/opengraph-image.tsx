import { ImageResponse } from 'next/og';
import { cacheLife } from 'next/cache';
import { transparentLogoDataUrl } from '@/lib/brandImage';
import { ownerLine } from '@/content/facts';
import { site } from '@/content/site';
import { seo } from '@/content/seo';

export const alt = seo.ogAlt;
export const size = { width: 1200, height: 630 };
export const contentType = 'image/png';

const INK = '#0B0B0C';
const PINK = '#FC1D8A';
const GOLD = '#FDCA57';
const SHADOW_ON_PINK = '#7A003C';
const PINK_ON_INK = '#FF6FB1';

/** Medallion centre and ring radius: the logo sits left, the words right. */
const CX = 318;
const CY = 300;
const MEDALLION = 430;
const RING_RADIUS = 243;

/** Approximate advance widths (em) of Unbounded Black capitals, to space the ring evenly. */
const GLYPH_EM: Record<string, number> = {
  ' ': 0.42,
  '✦': 1.0,
  I: 0.3,
  J: 0.64,
  M: 1.0,
  W: 1.1,
  N: 0.86,
  O: 0.84,
  Q: 0.84,
  G: 0.84,
  C: 0.8,
  D: 0.82,
  E: 0.7,
  F: 0.68,
  L: 0.66,
  S: 0.76,
  T: 0.72,
  Y: 0.78,
  K: 0.76,
  H: 0.86,
};

const svg = (body: string, w: number, h: number) =>
  `data:image/svg+xml;base64,${Buffer.from(
    `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}">${body}</svg>`,
  ).toString('base64')}`;

/** Sunburst behind the medallion, a soft glow at its centre and darker corners. */
const burst = (() => {
  const rays = 28;
  const reach = 1600;
  let wedges = '';
  for (let i = 0; i < rays; i += 2) {
    const a1 = (i * 2 * Math.PI) / rays;
    const a2 = ((i + 1) * 2 * Math.PI) / rays;
    const p = (a: number) =>
      `${(CX + reach * Math.cos(a)).toFixed(1)},${(CY + reach * Math.sin(a)).toFixed(1)}`;
    wedges += `<polygon points="${CX},${CY} ${p(a1)} ${p(a2)}"/>`;
  }
  return svg(
    `<defs>
      <radialGradient id="glow" cx="${CX}" cy="${CY}" r="430" gradientUnits="userSpaceOnUse">
        <stop offset="0" stop-color="#fff" stop-opacity="0.45"/>
        <stop offset="1" stop-color="#fff" stop-opacity="0"/>
      </radialGradient>
      <radialGradient id="edge" cx="${CX}" cy="${CY}" r="1000" gradientUnits="userSpaceOnUse">
        <stop offset="0.45" stop-color="#9e0050" stop-opacity="0"/>
        <stop offset="1" stop-color="#9e0050" stop-opacity="0.45"/>
      </radialGradient>
    </defs>
    <g fill="#FF4FA6">${wedges}</g>
    <rect width="1200" height="630" fill="url(#glow)"/>
    <rect width="1200" height="630" fill="url(#edge)"/>`,
    1200,
    630,
  );
})();

/** The site's four-point sparkle, gold with an ink outline. */
const sparkle = svg(
  `<path d="M50 4 C54 36 64 46 96 50 C64 54 54 64 50 96 C46 64 36 54 4 50 C36 46 46 36 50 4Z" fill="${GOLD}" stroke="${INK}" stroke-width="5" stroke-linejoin="round"/>`,
  100,
  100,
);

/** A soap bubble: translucent white, white rim, small highlight. */
const bubble = svg(
  `<circle cx="50" cy="50" r="46" fill="#fff" fill-opacity="0.22" stroke="#fff" stroke-width="5"/>
   <ellipse cx="34" cy="32" rx="12" ry="7" fill="#fff" transform="rotate(-35 34 32)"/>`,
  100,
  100,
);

/**
 * Brand fonts for the image (next/og needs TTF/OTF, not the site's WOFF2), subset to the text
 * drawn. Cached; if Google Fonts can't be reached the image still renders in the default font.
 */
async function brandFonts(text: string) {
  'use cache';
  cacheLife('max');
  const load = async (family: string, axes: string) => {
    try {
      const css = await fetch(
        `https://fonts.googleapis.com/css2?family=${family}:${axes}&text=${encodeURIComponent(text)}`,
        { signal: AbortSignal.timeout(8000) },
      ).then((r) => (r.ok ? r.text() : ''));
      const src = css.match(/src: url\((.+?)\) format\('(?:opentype|truetype)'\)/)?.[1];
      if (!src) return null;
      const font = await fetch(src, { signal: AbortSignal.timeout(8000) });
      return font.ok ? await font.arrayBuffer() : null;
    } catch {
      return null;
    }
  };
  const [unbounded, bodoni, poppins] = await Promise.all([
    load('Unbounded', 'wght@900'),
    load('Bodoni+Moda', 'ital,wght@1,800'),
    load('Poppins', 'wght@600'),
  ]);
  return { unbounded, bodoni, poppins };
}

/** Social preview: the logo medallion in a pink sunburst, ringed by the hero's slogan. */
export default async function OpenGraphImage() {
  const { business, home } = await site();
  const { hero } = home;

  const lines = hero.headingLines.map((l) => l.toUpperCase());
  const accent = hero.accentLine.accent;
  const accentRest = hero.accentLine.rest.toUpperCase();
  const mess = hero.mess.toUpperCase();
  const eyebrow = ownerLine.toUpperCase();
  const phone = business.phone.display;
  const ring = [...hero.ring.desktop.trim()];

  const fonts = await brandFonts(
    [...lines, accentRest, mess, eyebrow, phone, 'CALL', ring.join(''), accent].join(''),
  );
  const display = fonts.unbounded ? 'Unbounded' : 'sans-serif';
  const accentFont = fonts.bodoni ? 'Bodoni Moda' : 'serif';
  const body = fonts.poppins ? 'Poppins' : 'sans-serif';

  // Characters around the medallion, spaced by their width; the ✦ becomes a gold sparkle.
  const tracking = 0.14;
  const widths = ring.map((ch) => (GLYPH_EM[ch] ?? 0.78) + tracking);
  const ringFont = Math.min(24, (2 * Math.PI * RING_RADIUS) / widths.reduce((a, b) => a + b, 0));
  let travelled = 0;
  const ringDeg = widths.map((w) => {
    const centre = travelled + w / 2;
    travelled += w;
    return -90 + ((centre * ringFont) / RING_RADIUS) * (180 / Math.PI);
  });

  const decor: Array<{ src: string; x: number; y: number; s: number; r?: number }> = [
    { src: sparkle, x: 46, y: 40, s: 58 },
    { src: sparkle, x: 548, y: 118, s: 36, r: 15 },
    { src: sparkle, x: 1104, y: 34, s: 62, r: -10 },
    { src: sparkle, x: 1128, y: 300, s: 30 },
    { src: sparkle, x: 584, y: 468, s: 28, r: 20 },
    { src: sparkle, x: 30, y: 556, s: 34, r: 10 },
    { src: bubble, x: 10, y: 388, s: 50 },
    { src: bubble, x: 522, y: 34, s: 44 },
    { src: bubble, x: 1040, y: 520, s: 78 },
    { src: bubble, x: 548, y: 548, s: 30 },
    { src: bubble, x: 1142, y: 150, s: 34 },
  ];

  return new ImageResponse(
    <div
      style={{
        width: '100%',
        height: '100%',
        display: 'flex',
        position: 'relative',
        background: PINK,
        color: INK,
        fontFamily: body,
      }}
    >
      {/* eslint-disable @next/next/no-img-element, jsx-a11y/alt-text */}
      <img
        src={burst}
        width={1200}
        height={630}
        style={{ position: 'absolute', left: 0, top: 0 }}
      />

      {decor.map((d, i) => (
        <img
          key={i}
          src={d.src}
          width={d.s}
          height={d.s}
          style={{
            position: 'absolute',
            left: d.x,
            top: d.y,
            transform: `rotate(${d.r ?? 0}deg)`,
          }}
        />
      ))}

      {/* Slogan ring */}
      {ring.map((ch, i) => {
        if (ch === ' ') return null;
        const deg = ringDeg[i];
        const rad = (deg * Math.PI) / 180;
        const x = CX + RING_RADIUS * Math.cos(rad);
        const y = CY + RING_RADIUS * Math.sin(rad);
        const box = 32;
        return (
          <div
            key={i}
            style={{
              position: 'absolute',
              left: x - box / 2,
              top: y - box / 2,
              width: box,
              height: box,
              display: 'flex',
              alignItems: 'center',
              justifyContent: 'center',
              transform: `rotate(${deg + 90}deg)`,
              fontFamily: display,
              fontSize: ringFont,
              fontWeight: 900,
              color: INK,
            }}
          >
            {ch === '✦' ? <img src={sparkle} width={ringFont + 2} height={ringFont + 2} /> : ch}
          </div>
        );
      })}

      {/* Medallion: hard shadow, ink ring, pink ring, near-white disc, logo */}
      <div
        style={{
          position: 'absolute',
          left: CX - MEDALLION / 2,
          top: CY - MEDALLION / 2 + 14,
          width: MEDALLION,
          height: MEDALLION,
          borderRadius: 9999,
          background: SHADOW_ON_PINK,
        }}
      />
      <div
        style={{
          position: 'absolute',
          left: CX - MEDALLION / 2,
          top: CY - MEDALLION / 2,
          width: MEDALLION,
          height: MEDALLION,
          borderRadius: 9999,
          background: INK,
          padding: 11,
          display: 'flex',
        }}
      >
        <div
          style={{
            flex: 1,
            borderRadius: 9999,
            background: PINK,
            padding: 10,
            display: 'flex',
          }}
        >
          <div
            style={{
              flex: 1,
              borderRadius: 9999,
              background: '#FCFCFC',
              display: 'flex',
              alignItems: 'center',
              justifyContent: 'center',
            }}
          >
            <img src={transparentLogoDataUrl} width={340} height={236} />
          </div>
        </div>
      </div>
      {/* eslint-enable @next/next/no-img-element, jsx-a11y/alt-text */}

      {/* Words */}
      <div
        style={{
          position: 'absolute',
          left: 632,
          top: 0,
          width: 530,
          height: 630,
          display: 'flex',
          flexDirection: 'column',
          justifyContent: 'center',
          alignItems: 'flex-start',
        }}
      >
        <div
          style={{
            display: 'flex',
            background: INK,
            color: '#fff',
            borderRadius: 9999,
            padding: '9px 20px',
            fontSize: 17,
            fontWeight: 600,
            letterSpacing: 2.5,
          }}
        >
          {eyebrow}
        </div>

        <div
          style={{
            display: 'flex',
            flexDirection: 'column',
            marginTop: 22,
            fontFamily: display,
            fontWeight: 900,
            fontSize: 56,
            lineHeight: 1.02,
            letterSpacing: -1,
          }}
        >
          {lines.map((l) => (
            <div key={l} style={{ display: 'flex' }}>
              {l}
            </div>
          ))}
          <div style={{ display: 'flex', alignItems: 'baseline' }}>
            <span
              style={{
                fontFamily: accentFont,
                fontStyle: 'italic',
                fontWeight: 800,
                fontSize: 66,
                letterSpacing: 0,
                color: '#fff',
                textShadow: `3px 3px 0 ${INK}`,
              }}
            >
              {accent}
            </span>
            <span style={{ whiteSpace: 'pre' }}>{accentRest}</span>
          </div>
          <div
            style={{
              display: 'flex',
              fontSize: 112,
              lineHeight: 1,
              color: '#fff',
              textShadow: `7px 7px 0 ${INK}`,
              letterSpacing: -2,
            }}
          >
            {mess}
          </div>
        </div>

        <div
          style={{
            display: 'flex',
            alignItems: 'center',
            gap: 14,
            marginTop: 30,
            background: INK,
            color: '#fff',
            borderRadius: 9999,
            padding: '16px 30px',
            boxShadow: `0 7px 0 ${SHADOW_ON_PINK}`,
            fontFamily: display,
            fontWeight: 900,
            fontSize: 27,
          }}
        >
          <span style={{ color: PINK_ON_INK }}>CALL</span>
          <span>{phone}</span>
        </div>
      </div>
    </div>,
    {
      ...size,
      fonts: [
        fonts.unbounded && {
          name: 'Unbounded',
          data: fonts.unbounded,
          weight: 900 as const,
          style: 'normal' as const,
        },
        fonts.bodoni && {
          name: 'Bodoni Moda',
          data: fonts.bodoni,
          weight: 800 as const,
          style: 'italic' as const,
        },
        fonts.poppins && {
          name: 'Poppins',
          data: fonts.poppins,
          weight: 600 as const,
          style: 'normal' as const,
        },
      ].filter((f) => !!f),
    },
  );
}
