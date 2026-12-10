import { deployment, type Deployment } from '@/lib/deployment';
import { CONTACT_METHODS, phoneDigits, type ContactMethod } from '@/lib/contact/form';
import { SUBMIT_TIMEOUT_MS } from '@/lib/contact/submit';

/**
 * The job application form's answers, rules and sending. The same rules run on the server
 * (MopBoss.Server/Applications/ApplicationDto.cs); the lists below must match it.
 */

export const AVAILABILITIES = ['Full-time', 'Part-time', 'Either'] as const;
export const EXPERIENCE_LEVELS = [
  'None yet',
  'Less than 1 year',
  '1 to 3 years',
  'More than 3 years',
] as const;
export { CONTACT_METHODS };

export type ApplicationAnswers = {
  name: string;
  phone: string;
  email: string;
  preferredContact: ContactMethod | '';
  location: string;
  availability: string;
  experience: string;
  /** 'yes', 'no' or '' (not answered). */
  hasTransportation: '' | 'yes' | 'no';
  about: string;
  /** Honeypot. People never see it; bots fill it in. */
  website: string;
};

export type ApplicationField = keyof ApplicationAnswers;

export const emptyApplication = (): ApplicationAnswers => ({
  name: '',
  phone: '',
  email: '',
  preferredContact: '',
  location: '',
  availability: '',
  experience: '',
  hasTransportation: '',
  about: '',
  website: '',
});

export type ApplicationProblem = 'required' | 'format' | 'needed' | 'invalid';
export type ApplicationErrors = Partial<Record<ApplicationField, ApplicationProblem>>;

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const CONTROL = /[\u0000-\u001f\u007f]/;
const TEXT_CONTROL = /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]/;

/** In the order the fields appear. Empty means ready to send. */
export function validateApplication(a: ApplicationAnswers): ApplicationErrors {
  const e: ApplicationErrors = {};
  const name = a.name.trim();
  const email = a.email.trim();
  const location = a.location.trim();
  if (!name) e.name = 'required';
  else if (CONTROL.test(name)) e.name = 'invalid';
  if (phoneDigits(a.phone) < 10 || phoneDigits(a.phone) > 15) e.phone = 'required';
  if (email && !EMAIL.test(email)) e.email = 'format';
  else if (!email && a.preferredContact === 'Email') e.email = 'needed';
  if (!a.preferredContact) e.preferredContact = 'required';
  if (location.length < 2 || !/[\p{L}\p{N}]/u.test(location)) e.location = 'required';
  else if (CONTROL.test(location)) e.location = 'invalid';
  if (!(AVAILABILITIES as readonly string[]).includes(a.availability)) e.availability = 'required';
  if (!(EXPERIENCE_LEVELS as readonly string[]).includes(a.experience)) e.experience = 'required';
  if (!a.hasTransportation) e.hasTransportation = 'required';
  if (!a.about.trim()) e.about = 'required';
  else if (TEXT_CONTROL.test(a.about)) e.about = 'invalid';
  return e;
}

export const APPLICATION_FIELD_ORDER: readonly ApplicationField[] = [
  'name',
  'phone',
  'email',
  'preferredContact',
  'location',
  'availability',
  'experience',
  'hasTransportation',
  'about',
];

export type ApplicationPayload = {
  name: string;
  phone: string;
  email?: string;
  preferredContact: string;
  location: string;
  availability: string;
  experience: string;
  hasTransportation: boolean;
  about: string;
  website: string;
  submittedAt: string;
};

export function toApplicationPayload(
  a: ApplicationAnswers,
  now: Date = new Date(),
): ApplicationPayload {
  return {
    name: a.name.trim(),
    phone: a.phone.trim(),
    ...(a.email.trim() ? { email: a.email.trim() } : {}),
    preferredContact: a.preferredContact,
    location: a.location.trim(),
    availability: a.availability,
    experience: a.experience,
    hasTransportation: a.hasTransportation === 'yes',
    about: a.about.trim(),
    website: a.website,
    submittedAt: now.toISOString(),
  };
}

export type ApplicationFailure =
  'invalid' | 'rate-limited' | 'uncertain' | 'conflict' | 'unavailable';
export type ApplicationOutcome =
  | { ok: true; mode: 'live'; reference: string }
  | { ok: true; mode: 'demo' }
  | { ok: false; failure: ApplicationFailure };

const REFERENCE = /^AP-[0-9A-Z]{6,9}$/;

/**
 * Sends an application. Same rules as the contact form: a network error, timeout, 5xx or a
 * malformed reply is "uncertain", and retrying with the same key is safe.
 */
export async function submitApplication(
  payload: ApplicationPayload,
  idempotencyKey: string,
  resolved: Deployment = deployment,
  timeoutMs = SUBMIT_TIMEOUT_MS,
): Promise<ApplicationOutcome> {
  if (resolved.mode === 'demo') {
    await new Promise((r) => setTimeout(r, 600));
    return { ok: true, mode: 'demo' };
  }
  if (resolved.mode !== 'live' || !resolved.quoteApiUrl)
    return { ok: false, failure: 'unavailable' };

  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  try {
    const response = await fetch(`${resolved.quoteApiUrl}/api/applications`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
      body: JSON.stringify(payload),
      signal: controller.signal,
      credentials: 'omit',
    });
    if (response.status === 200 || response.status === 202) {
      const data = (await response.json().catch(() => null)) as { reference?: unknown } | null;
      return typeof data?.reference === 'string' && REFERENCE.test(data.reference)
        ? { ok: true, mode: 'live', reference: data.reference }
        : { ok: false, failure: 'uncertain' };
    }
    if (response.status === 429) return { ok: false, failure: 'rate-limited' };
    if (response.status === 422) return { ok: false, failure: 'conflict' };
    if (response.status >= 500) return { ok: false, failure: 'uncertain' };
    return { ok: false, failure: 'invalid' };
  } catch {
    return { ok: false, failure: 'uncertain' };
  } finally {
    clearTimeout(timer);
  }
}
