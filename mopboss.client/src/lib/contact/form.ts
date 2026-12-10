/**
 * The contact form's answers and rules. Linda quotes every job in person after a
 * walkthrough, so the form asks only how to reach someone and what they need: no home
 * size, address, add-ons or prices. The same rules run on the server (InquiryDto.cs).
 */

export const CONTACT_METHODS = ['Call', 'Text', 'Email'] as const;
export type ContactMethod = (typeof CONTACT_METHODS)[number];

/** Reserved service id for "Other / Not sure"; never a published service's id. */
export const NOT_SURE_KEY = 'not-sure';
export const NOT_SURE_NAME = 'Other / Not sure';

/** The service that asks "How often?" (one-time or recurring residential cleaning). */
export const FREQUENCY_SERVICE_KEY = 'residential';
/** The answers to "How often?". Same list as the server (InquiryDto.Frequencies). */
export const FREQUENCIES = [
  'One-time',
  'Weekly',
  'Every two weeks',
  'Monthly',
  'Not sure yet',
] as const;

/** Whether the chosen service asks how often. */
export const asksFrequency = (service: string) => service === FREQUENCY_SERVICE_KEY;

export type ContactAnswers = {
  name: string;
  email: string;
  phone: string;
  preferredContact: ContactMethod | '';
  location: string;
  /** A service id, or NOT_SURE_KEY. */
  service: string;
  /** One of FREQUENCIES, or empty. Optional, and sent only for FREQUENCY_SERVICE_KEY. */
  frequency: string;
  message: string;
  /** Honeypot. People never see it; bots fill it in. */
  website: string;
};

export type ContactField = keyof ContactAnswers;

export function emptyAnswers(): ContactAnswers {
  return {
    name: '',
    email: '',
    phone: '',
    preferredContact: '',
    location: '',
    service: '',
    frequency: '',
    message: '',
    website: '',
  };
}

export type SubmitFailure =
  /** The server refused some details (should not happen: the form validates first). */
  | 'invalid'
  /** Too many inquiries from this connection; try again later. */
  | 'rate-limited'
  /** Network error, timeout or server error: it may or may not be stored. Retrying is safe. */
  | 'uncertain'
  /** The idempotency key was already used for different details (a new key is drawn on retry). */
  | 'conflict'
  /** Production build without an API: online inquiries are unavailable. */
  | 'unavailable'
  /** The chosen service was switched off after the page loaded: pick again from the current list. */
  | 'service-unavailable';

export type SubmitResult = { mode: 'demo' } | { mode: 'live'; reference: string };

/** Which problem each field has; the wording lives in content/contact.ts. */
export type FieldProblem =
  | 'required'
  | 'email-format'
  | 'phone-format'
  | 'phone-needed'
  | 'email-needed'
  | 'location'
  | 'invalid';
export type FieldErrors = Partial<Record<ContactField, FieldProblem>>;

// Same rule as the server (InquiryDto.EmailPattern).
const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const CONTROL = /[\u0000-\u001f\u007f]/;
const MESSAGE_CONTROL = /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]/;

export const phoneDigits = (phone: string) => phone.replace(/\D/g, '').length;

/** Every problem with the answers, in the order the fields appear. Empty means ready to send. */
export function validate(a: ContactAnswers): FieldErrors {
  const errors: FieldErrors = {};
  const name = a.name.trim();
  const email = a.email.trim();
  const phone = a.phone.trim();
  const location = a.location.trim();

  if (!name) errors.name = 'required';
  else if (CONTROL.test(name)) errors.name = 'invalid';

  if (!a.preferredContact) errors.preferredContact = 'required';

  const wantsPhone = a.preferredContact === 'Call' || a.preferredContact === 'Text';
  if (phone && (phoneDigits(phone) < 10 || phoneDigits(phone) > 15)) errors.phone = 'phone-format';
  else if (!phone && wantsPhone) errors.phone = 'phone-needed';

  if (email && !EMAIL.test(email)) errors.email = 'email-format';
  else if (!email && a.preferredContact === 'Email') errors.email = 'email-needed';

  if (location.length < 2 || !/[\p{L}\p{N}]/u.test(location)) errors.location = 'location';
  else if (CONTROL.test(location)) errors.location = 'invalid';

  if (!a.service) errors.service = 'required';
  if (
    asksFrequency(a.service) &&
    a.frequency &&
    !(FREQUENCIES as readonly string[]).includes(a.frequency)
  )
    errors.frequency = 'invalid';

  if (!a.message.trim()) errors.message = 'required';
  else if (MESSAGE_CONTROL.test(a.message)) errors.message = 'invalid';

  return errors;
}

/** The order errors are listed and focused in (matches the form). */
export const FIELD_ORDER: readonly ContactField[] = [
  'name',
  'preferredContact',
  'phone',
  'email',
  'location',
  'service',
  'frequency',
  'message',
];

export function firstError(errors: FieldErrors): ContactField | null {
  return FIELD_ORDER.find((f) => errors[f]) ?? null;
}

export function firstName(name: string, fallback: string): string {
  return name.trim().split(/\s+/)[0] || fallback;
}
