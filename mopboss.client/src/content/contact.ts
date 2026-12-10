import type { Headline } from '@/components/ui/Type';
import { NOT_SURE_KEY, NOT_SURE_NAME, type FieldProblem } from '@/lib/contact/form';
import options from './contact-options.json';
import type { Service } from './services';

/**
 * The contact page. NEW COPY (needs Linda's approval). Linda quotes every job in person
 * after a walkthrough, so this page never offers prices, instant quotes, availability or
 * appointments: it collects an inquiry and says Linda will be in touch.
 */

/** `value` is what's sent; `label` is what visitors see. */
export type ServiceChoice = { value: string; label: string };

/** Published services (id sent, name shown), then "Other / Not sure". */
export const serviceChoices = (
  list: readonly Pick<Service, 'slug' | 'name'>[],
): ServiceChoice[] => [
  ...list.map((s) => ({ value: s.slug, label: s.name })),
  { value: NOT_SURE_KEY, label: NOT_SURE_NAME },
];

/** The built-in services the API knows (ids, names and hints match services.ts; a test checks). */
export const builtInServices: ReadonlyArray<{ key: string; name: string; hint: string }> =
  options.services;

export const contactCopy = {
  exit: 'Exit',
  eyebrow: 'Get in touch',
  heading: ["Let's talk about ", { accent: 'your home.' }] as Headline,
  lead: "Tell Linda a little about what you need and the best way to reach you. She'll get in touch to talk it through and arrange a walkthrough. Every quote is personal, given once she has seen your home.",
  formLabel: 'Contact Mop Boss',
  fields: {
    name: 'Your name',
    preferredContact: 'How should Linda reach you?',
    methods: { Call: 'Call me', Text: 'Text me', Email: 'Email me' },
    phone: 'Phone',
    email: 'Email',
    location: 'City or ZIP code',
    locationHint: 'So Linda knows you are in her area. No street address needed.',
    service: 'What can we help with?',
    servicePlaceholder: 'Choose one',
    frequency: 'How often?',
    frequencyPlaceholder: 'Choose one',
    frequencyHint: 'One-time, or a standing date. You can decide with Linda later.',
    message: 'Your message',
    messageHint: 'A few words about your home and what you have in mind.',
    optional: '(optional)',
    neededFor: (method: string) => `(needed to ${method.toLowerCase()} you)`,
  },
  errors: {
    name: { required: 'Add your name.', invalid: 'Your name can only be on one line.' },
    preferredContact: { required: 'Choose how Linda should reach you.' },
    phone: {
      'phone-needed': 'Add a phone number so Linda can call or text you.',
      'phone-format': 'Check the phone number, it needs at least 10 digits.',
    },
    email: {
      'email-needed': 'Add an email address so Linda can email you.',
      'email-format': 'Check the email address, it looks incomplete.',
    },
    location: {
      location: 'Add your city or ZIP code.',
      invalid: 'Your city or ZIP code can only be on one line.',
    },
    service: { required: 'Choose a service, or Other / Not sure.' },
    frequency: { invalid: 'Choose how often from the list.' },
    message: {
      required: 'Tell Linda a little about what you need.',
      invalid: 'The message contains characters that cannot be used.',
    },
  } satisfies Record<string, Partial<Record<FieldProblem, string>>>,
  errorSummary: (count: number) =>
    count === 1 ? 'Please fix 1 thing below.' : `Please fix ${count} things below.`,
  send: 'Send to Linda',
  sending: 'Sending…',
  submitNote: 'No payment and no booking. Linda will be in touch to talk it through.',
  sheet: {
    title: 'What happens next',
    accent: 'no pressure',
    label: 'What happens after you get in touch',
    note: 'Every quote is personal, given in person after the walkthrough.',
    replies: (when: string) => `Linda usually replies ${when}.`,
    questions: 'Prefer to talk? Call Linda at',
  },
  /** Never implies a walkthrough or appointment is confirmed. */
  done: {
    eyebrow: 'Inquiry received',
    heading: (firstName: string): Headline => [
      'Thanks, ',
      { accent: `${firstName}.`, block: true },
    ],
    fallbackName: 'boss',
    referenceLabel: 'Your reference',
    body: 'Mop Boss has received your inquiry. Linda will contact you to discuss your cleaning needs. Need her sooner? Call',
    home: 'Back to home',
    another: 'Send another message',
  },
  demo: {
    eyebrow: 'Demo only',
    heading: (firstName: string): Headline => [
      'Nothing was sent, ',
      { accent: `${firstName}.`, block: true },
    ],
    body: 'This site is in demo mode, so your message was not sent and Linda has not received it. To reach her, call',
    stamp: 'Demo only · nothing was sent',
  },
  /** Shown only when JavaScript is off: the form cannot work without it. */
  noScript: 'This contact form needs JavaScript. You can also call Linda at',
  /** Send failures. Each ends with the phone number, and what was typed is always kept. */
  failures: {
    invalid:
      "Some of these details weren't accepted. Please check them and send again, or call Linda at",
    'rate-limited':
      'Too many messages came from this connection in the last few minutes. Please try again in about 10 minutes, or call Linda at',
    uncertain:
      "We couldn't confirm your message reached us. Everything you typed is still here: sending again is safe and won't create a duplicate. Or call Linda at",
    conflict: 'Something got out of step. Please send again, or call Linda at',
    unavailable: "The contact form isn't available right now. Please call Linda at",
    'service-unavailable':
      "That service isn't offered right now, so please choose another, or Other / Not sure. Everything else you typed is kept. Questions? Call Linda at",
  },
} as const;
