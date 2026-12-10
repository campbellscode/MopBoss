import { describe, expect, it } from 'vitest';
import { verifySignature } from '@/lib/siteHooks';
import {
  documents,
  fieldsByPath,
  getPath,
  headlineToMarker,
  markerToHeadline,
  parseRich,
  toE164,
} from './editing';
import * as content from './index';
import { seo } from './seo';
import { applyDocuments, sign } from './site';

const doc = (fields: Record<string, string>) => ({ x: { version: 1, body: { fields } } });

describe('editable schema', () => {
  it('points every field at real content (or a fact the site hides until set)', () => {
    const base = { ...content, seo };
    for (const path of Object.keys(fieldsByPath)) {
      if (/^(social\.|business\.address|business\.addressVisibility)/.test(path)) continue;
      const value = getPath(base, path);
      expect(value === null || value !== undefined, path).toBe(true);
    }
    expect(Object.keys(documents)).toEqual(['home', 'about', 'business', 'seo']);
  });
});

describe('headlines', () => {
  it('round-trip the pink words and keep the design style', () => {
    const why = content.home.why.heading;
    expect(headlineToMarker(why)).toBe("Because *“good enough”* isn't.");
    expect(markerToHeadline('Because *sloppy* is out.', why)).toEqual([
      'Because ',
      { accent: 'sloppy', tone: 'boss' },
      ' is out.',
    ]);
    expect(markerToHeadline('No pink words', why)).toEqual(['No pink words']);
    expect(markerToHeadline('Ready for *more?*', content.home.cta.heading)).toEqual([
      'Ready for ',
      { outline: 'more?' },
    ]);
  });
});

describe('rich text', () => {
  it('allows bold, italic and safe links only, as data (never HTML)', () => {
    expect(
      parseRich('Hi **there** and *you*.\n\nCall [me](tel:+15133194988) or [see](/services).'),
    ).toEqual([
      [
        { text: 'Hi ' },
        { text: 'there', bold: true },
        { text: ' and ' },
        { text: 'you', italic: true },
        { text: '.' },
      ],
      [
        { text: 'Call ' },
        { text: 'me', href: 'tel:+15133194988' },
        { text: ' or ' },
        { text: 'see', href: '/services' },
        { text: '.' },
      ],
    ]);
    expect(parseRich('[bad](javascript:alert(1))')[0][0]).toEqual({ text: 'bad' }); // link dropped, words kept
    expect(parseRich('<script>alert(1)</script>')[0][0].text).toBe('<script>alert(1)</script>'); // shown as text
  });
});

describe('applying published content', () => {
  it('changes only what was published and keeps everything else', () => {
    const site = applyDocuments(
      doc({ 'home.hero.intro.mobile': 'New phone line', 'home.why.heading': 'Because *we* care.' }),
    );
    expect(site.home.hero.intro.mobile).toBe('New phone line');
    expect(site.home.hero.intro.desktop).toBe(content.home.hero.intro.desktop);
    expect(site.home.why.heading).toEqual(['Because ', { accent: 'we', tone: 'boss' }, ' care.']);
    expect(content.home.hero.intro.mobile).not.toBe('New phone line'); // defaults never mutated
  });

  it('shows facts once set, hides them when cleared, and keeps page wording when emptied', () => {
    const site = applyDocuments(
      doc({
        'business.email': 'hello@example.com',
        'linda.note': '',
        'home.hero.intro.desktop': '',
      }),
    );
    expect(site.business.email).toBe('hello@example.com');
    expect(site.linda.note).toBeNull();
    expect(site.home.hero.intro.desktop).toBe(content.home.hero.intro.desktop);
  });

  it('updates every call link when the phone number changes', () => {
    const site = applyDocuments(doc({ 'business.phone.display': '(513) 555-0199' }));
    expect(site.business.phone.e164).toBe('+15135550199');
    expect(site.telHref).toBe('tel:+15135550199');
    expect(site.callLinda).toBe('Call (513) 555-0199');
    expect(toE164('+44 20 7946 0958')).toBe('+442079460958');
  });

  it('only shows as much address as Linda chose', () => {
    const fields = {
      'business.address.streetAddress': '1 Main St',
      'business.address.addressLocality': 'Cincinnati',
      'business.address.addressRegion': 'OH',
      'business.address.postalCode': '45202',
    };
    expect(applyDocuments(doc(fields)).business.address).toBeNull();
    expect(
      applyDocuments(doc({ ...fields, 'business.addressVisibility': 'city' })).business.address,
    ).toEqual({
      addressLocality: 'Cincinnati',
      addressRegion: 'OH',
    });
    expect(
      applyDocuments(doc({ ...fields, 'business.addressVisibility': 'full' })).business.address,
    ).toMatchObject({
      streetAddress: '1 Main St',
      postalCode: '45202',
    });
  });

  it('ignores anything outside the schema', () => {
    const site = applyDocuments(
      doc({ 'nav.main.0.href': 'https://evil.example', 'business.name': 'Not Mop Boss' }),
    );
    expect(site.nav.main[0].href).toBe('/services');
    expect(site.business.name).toBe('Mop Boss');
  });
});

describe('site hooks', () => {
  const secret = 'a-shared-secret-of-at-least-32-chars!!';
  it('accept only fresh requests signed with the shared secret', () => {
    const now = 1_800_000_000;
    const ts = String(now);
    const good = sign(secret, ts, '{"documents":["home"]}');
    expect(verifySignature(secret, ts, good, '{"documents":["home"]}', now)).toBe(true);
    expect(verifySignature(secret, ts, good, '{"documents":["about"]}', now)).toBe(false);
    expect(
      verifySignature(secret, String(now - 600), sign(secret, String(now - 600), ''), '', now),
    ).toBe(false);
    expect(verifySignature('short', ts, sign('short', ts, ''), '', now)).toBe(false);
    expect(verifySignature(secret, ts, null, '', now)).toBe(false);
    expect(verifySignature(undefined, ts, good, '', now)).toBe(false);
  });
});
