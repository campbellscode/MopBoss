import type { Unconfirmed } from './facts';

/**
 * DRAFT: the service categories are suggestions awaiting Linda's approval (she dropped
 * move-in / move-out and folded recurring housekeeping into residential, Dec 2026).
 * Edit, add or remove services here; the homepage menu, mobile rail, services page,
 * jump navigation and contact form all read from this list.
 */

export type ServiceIcon = 'home' | 'bucket' | 'key' | 'repeat' | 'gem';
export type ServiceGround = 'white' | 'blush' | 'ink' | 'pink';

export type Service = {
  slug: string;
  name: string;
  /** Short label for the services page jump navigation. */
  jumpLabel: string;
  /** One-liner for the homepage menu and the mobile rail. */
  summary: string;
  /** Italic tagline on the services page. */
  tagline: string;
  /** Paragraph on the services page. */
  description: string;
  /** "Good for" pills on the services page. */
  goodFor: readonly string[];
  /** A few words that sum the service up (shown in the Command Center). */
  quoteHint: string;
  icon: ServiceIcon;
  ground: ServiceGround;
  /** NEEDED: what is included, in Linda's words. */
  inclusions: Unconfirmed<readonly string[]>;
  /** Not shown on the site: Linda prices every home in person after a walkthrough. Kept for Linda's records. */
  pricing: Unconfirmed<string>;
  /** Audit-mode label for the inclusions placeholder (the prototype words it per service). */
  inclusionsPlaceholder: string;
};

export const services: readonly Service[] = [
  {
    slug: 'residential',
    name: 'Residential Cleaning',
    jumpLabel: 'Residential',
    summary: 'One-time or recurring: weekly, every two weeks or monthly, tailored to your home.',
    tagline: 'Tailored to your home.',
    description:
      'Book a one-time clean, or keep a standing date weekly, every two weeks or monthly. Every clean is tailored to your home: Linda learns what matters most to you during the walkthrough, so it gets done the way you like it.',
    goodFor: ['One-time cleans', 'Weekly', 'Every two weeks', 'Monthly'],
    quoteHint: 'One-time or recurring',
    icon: 'home',
    ground: 'white',
    inclusions: null,
    pricing: null,
    inclusionsPlaceholder: "[What's included — confirm]",
  },
  {
    slug: 'deep',
    name: 'Deep Cleaning',
    jumpLabel: 'Deep',
    summary: 'Top-to-bottom detail for homes that need the full boss treatment.',
    tagline: 'The full boss treatment.',
    description: "A top-to-bottom, detail-first clean for when the regular routine isn't enough.",
    goodFor: ['Seasonal resets', 'Before guests arrive', 'A fresh start'],
    quoteHint: 'Top-to-bottom detail',
    icon: 'bucket',
    ground: 'blush',
    inclusions: null,
    pricing: null,
    inclusionsPlaceholder: "[What's included — confirm]",
  },
  {
    slug: 'specialty',
    name: 'Specialty Cleaning',
    jumpLabel: 'Specialty',
    summary: 'Got something particular? Ask the boss.',
    tagline: 'Something particular? Ask the boss.',
    description:
      'A one-off job or a tricky space? Tell Linda what you need and she will tell you straight.',
    goodFor: ['One-off jobs', 'Tricky spaces', 'Special requests'],
    quoteHint: 'Something particular',
    icon: 'gem',
    ground: 'pink',
    inclusions: null,
    pricing: null,
    inclusionsPlaceholder: '[Specialty list — confirm with Linda]',
  },
];

/** Two-digit number shown beside each service, e.g. "01". */
export const serviceNumber = (index: number) => String(index + 1).padStart(2, '0');
