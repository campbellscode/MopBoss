'use client';

import Image from 'next/image';
import Link from 'next/link';
import { useEffect, useId, useRef, useState, type FormEvent } from 'react';
import logo from '@/assets/brand/mopboss-logo.png';
import { PlaceholderChip } from '@/components/content/Placeholder';
import { ArrowRight, Eyebrow, Sparkle, renderHeadline } from '@/components/ui';
import { bossClassName, ghostClassName } from '@/components/ui/Button';
import {
  brand,
  business as defaultBusiness,
  contactCopy,
  home,
  nav,
  serviceChoices,
  services as defaultServices,
  telHref as defaultTelHref,
  type Service,
} from '@/content';
import {
  CONTACT_METHODS,
  FREQUENCIES,
  NOT_SURE_NAME,
  asksFrequency,
  emptyAnswers,
  firstError,
  firstName,
  validate,
  type ContactAnswers,
  type ContactField,
  type FieldErrors,
  type SubmitFailure,
  type SubmitResult,
} from '@/lib/contact/form';
import { newIdempotencyKey } from '@/lib/contact/idempotency';
import { submitInquiry, toPayload } from '@/lib/contact/submit';
import styles from './ContactForm.module.css';

const cx = (...parts: Array<string | false | undefined>) => parts.filter(Boolean).join(' ');

type ContactService = Pick<Service, 'slug' | 'name'>;
export type ProcessStep = { title: string; body: string };

export type ContactFormProps = {
  /** Services offered now (published), in order. */
  services?: readonly ContactService[];
  business?: typeof defaultBusiness;
  telHref?: string;
  /** The homepage's "How it works" steps, as published. */
  steps?: readonly ProcessStep[];
};

const defaultSteps: ProcessStep[] = home.process.steps.map((s) => ({
  title: s.title,
  body: s.body.desktop,
}));

/**
 * One page, one form: name, how to reach them, where they are, what they need and a
 * message. Nothing about prices or bookings; Linda follows up and quotes in person. If a
 * service is switched off while someone is typing, the API's current list replaces this
 * one and everything else they typed is kept.
 */
export function ContactForm({
  services: initialServices = defaultServices,
  business = defaultBusiness,
  telHref = defaultTelHref,
  steps = defaultSteps,
}: ContactFormProps) {
  const [services, setServices] = useState<readonly ContactService[]>(initialServices);
  const [answers, setAnswers] = useState<ContactAnswers>(emptyAnswers);
  const [attempted, setAttempted] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [failure, setFailure] = useState<SubmitFailure | null>(null);
  const [result, setResult] = useState<SubmitResult | null>(null);
  const keyRef = useRef<string | null>(null);
  const summaryRef = useRef<HTMLParagraphElement>(null);
  const doneHeadingRef = useRef<HTMLHeadingElement>(null);
  const formRef = useRef<HTMLFormElement>(null);
  const mounted = useRef(true);
  const ids = useId();

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  useEffect(() => {
    if (result) doneHeadingRef.current?.focus();
  }, [result]);

  const errors: FieldErrors = attempted ? validate(answers) : {};
  const errorCount = Object.keys(errors).length;
  const fieldId = (f: ContactField) => `${ids}-${f}`;
  const errorId = (f: ContactField) => `${ids}-${f}-error`;

  /** New details mean a new inquiry: drop the old key and any stale send failure. */
  const change = (field: ContactField, value: string) => {
    if (submitting) return;
    setAnswers((a) => (a[field] === value ? a : { ...a, [field]: value }));
    keyRef.current = null;
    setFailure(null);
  };

  const focusField = (field: ContactField) => {
    const el =
      field === 'preferredContact'
        ? formRef.current?.querySelector<HTMLInputElement>(`input[name="preferredContact"]`)
        : (document.getElementById(fieldId(field)) as HTMLElement | null);
    el?.focus();
  };

  const onSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (submitting) return; // no double sends
    setAttempted(true);
    const problems = validate(answers);
    const first = firstError(problems);
    if (first) {
      setFailure(null);
      // The summary is announced (role="alert"); focus goes to the first field to fix.
      requestAnimationFrame(() => focusField(first));
      return;
    }
    // A retry of the same details keeps its key, so the server stores it only once.
    keyRef.current ??= newIdempotencyKey();
    const key = keyRef.current;
    const serviceName =
      services.find((s) => s.slug === answers.service)?.name ??
      (answers.service ? NOT_SURE_NAME : '');
    setSubmitting(true);
    setFailure(null);
    const outcome = await submitInquiry(toPayload(answers, undefined, serviceName), key);
    if (!mounted.current) return;
    setSubmitting(false);
    if (outcome.ok) {
      setResult(outcome.result);
      return;
    }
    if (outcome.failure === 'conflict') keyRef.current = null;
    if (outcome.services) {
      setServices(outcome.services.map((s) => ({ slug: s.key, name: s.name })));
      setAnswers((a) => ({ ...a, service: '' }));
      keyRef.current = null;
    }
    setFailure(outcome.failure);
  };

  const restart = () => {
    setAnswers(emptyAnswers());
    setAttempted(false);
    setFailure(null);
    setResult(null);
    keyRef.current = null;
  };

  const method = answers.preferredContact;
  const phoneNeeded = method === 'Call' || method === 'Text';
  const emailNeeded = method === 'Email';
  const choices = serviceChoices(services);

  const describedBy = (field: ContactField, hint?: string) =>
    [hint, errors[field] ? errorId(field) : undefined].filter(Boolean).join(' ') || undefined;

  const errorText = (field: ContactField) => {
    const problem = errors[field];
    if (!problem) return null;
    const messages = contactCopy.errors[field as keyof typeof contactCopy.errors] as
      Record<string, string> | undefined;
    return (
      <span id={errorId(field)} className={styles.fieldError}>
        {messages?.[problem] ?? Object.values(messages ?? {})[0]}
      </span>
    );
  };

  return (
    <div className={styles.page}>
      <a className="skip-link" href="#main">
        {nav.skipLink}
      </a>
      <header className={styles.header}>
        <div className={cx(styles.wrap, styles.headerInner)}>
          <Link href="/" aria-label={nav.homeAriaLabel} className={styles.logoLink}>
            <Image src={logo} alt={brand.logoAlt} width={84} height={58} className={styles.logo} />
          </Link>
          <div className={styles.headerRight}>
            <a href={telHref} className={styles.headerCall}>
              {business.phone.display}
            </a>
            <Link href="/" className={styles.exit}>
              {contactCopy.exit}
            </Link>
          </div>
        </div>
      </header>

      <main id="main" tabIndex={-1} className={cx(styles.wrap, styles.main)}>
        <noscript>
          <p className={styles.noscript}>
            {contactCopy.noScript} <a href={telHref}>{business.phone.display}</a>.
          </p>
        </noscript>

        <div className={styles.formCol}>
          {result ? (
            <Done
              result={result}
              name={answers.name}
              headingRef={doneHeadingRef}
              business={business}
              telHref={telHref}
              onRestart={restart}
            />
          ) : (
            <>
              <div className={styles.head}>
                <Eyebrow className={styles.eyebrow}>{contactCopy.eyebrow}</Eyebrow>
                <h1 className={cx('display', styles.title)}>
                  {renderHeadline(contactCopy.heading)}
                </h1>
                <p className={styles.lead}>{contactCopy.lead}</p>
              </div>

              <form
                ref={formRef}
                className={styles.form}
                onSubmit={onSubmit}
                noValidate
                aria-label={contactCopy.formLabel}
                aria-busy={submitting}
              >
                <p
                  ref={summaryRef}
                  tabIndex={-1}
                  role="alert"
                  className={errorCount ? styles.errorSummary : 'visually-hidden'}
                >
                  {errorCount ? contactCopy.errorSummary(errorCount) : ''}
                </p>

                <div className={styles.fields}>
                  <div className={styles.field}>
                    <label htmlFor={fieldId('name')} className={styles.label}>
                      {contactCopy.fields.name}
                    </label>
                    <input
                      id={fieldId('name')}
                      name="name"
                      autoComplete="name"
                      maxLength={100}
                      required
                      value={answers.name}
                      onChange={(e) => change('name', e.target.value)}
                      aria-invalid={!!errors.name}
                      aria-describedby={describedBy('name')}
                    />
                    {errorText('name')}
                  </div>
                </div>

                <fieldset
                  className={styles.methods}
                  aria-invalid={!!errors.preferredContact}
                  aria-describedby={describedBy('preferredContact')}
                >
                  <legend>{contactCopy.fields.preferredContact}</legend>
                  <div className={styles.methodCards}>
                    {CONTACT_METHODS.map((m) => {
                      const on = method === m;
                      return (
                        <label
                          key={m}
                          className={cx(
                            styles.method,
                            on && styles.methodOn,
                            !!errors.preferredContact && styles.methodInvalid,
                          )}
                        >
                          <input
                            type="radio"
                            name="preferredContact"
                            value={m}
                            checked={on}
                            required
                            onChange={() => change('preferredContact', m)}
                          />
                          <span>{contactCopy.fields.methods[m]}</span>
                          <span className={styles.dot} aria-hidden="true" />
                        </label>
                      );
                    })}
                  </div>
                  {errorText('preferredContact')}
                </fieldset>

                <div className={styles.fields}>
                  <div className={styles.field}>
                    <label htmlFor={fieldId('phone')} className={styles.label}>
                      {contactCopy.fields.phone}
                      <span className={styles.optional}>
                        {phoneNeeded
                          ? contactCopy.fields.neededFor(method)
                          : contactCopy.fields.optional}
                      </span>
                    </label>
                    <input
                      id={fieldId('phone')}
                      name="phone"
                      type="tel"
                      inputMode="tel"
                      autoComplete="tel"
                      maxLength={30}
                      required={phoneNeeded}
                      value={answers.phone}
                      onChange={(e) => change('phone', e.target.value)}
                      aria-invalid={!!errors.phone}
                      aria-describedby={describedBy('phone')}
                    />
                    {errorText('phone')}
                  </div>
                  <div className={styles.field}>
                    <label htmlFor={fieldId('email')} className={styles.label}>
                      {contactCopy.fields.email}
                      <span className={styles.optional}>
                        {emailNeeded
                          ? contactCopy.fields.neededFor(method)
                          : contactCopy.fields.optional}
                      </span>
                    </label>
                    <input
                      id={fieldId('email')}
                      name="email"
                      type="email"
                      inputMode="email"
                      autoComplete="email"
                      maxLength={254}
                      required={emailNeeded}
                      value={answers.email}
                      onChange={(e) => change('email', e.target.value)}
                      aria-invalid={!!errors.email}
                      aria-describedby={describedBy('email')}
                    />
                    {errorText('email')}
                  </div>
                </div>

                <div className={styles.fields}>
                  <div className={styles.field}>
                    <label htmlFor={fieldId('location')} className={styles.label}>
                      {contactCopy.fields.location}
                    </label>
                    <input
                      id={fieldId('location')}
                      name="location"
                      autoComplete="address-level2"
                      maxLength={100}
                      required
                      value={answers.location}
                      onChange={(e) => change('location', e.target.value)}
                      aria-invalid={!!errors.location}
                      aria-describedby={describedBy('location', `${ids}-location-hint`)}
                    />
                    <span id={`${ids}-location-hint`} className={styles.hint}>
                      {contactCopy.fields.locationHint}
                    </span>
                    {errorText('location')}
                  </div>
                  <div className={styles.field}>
                    <label htmlFor={fieldId('service')} className={styles.label}>
                      {contactCopy.fields.service}
                    </label>
                    <select
                      id={fieldId('service')}
                      name="service"
                      required
                      value={answers.service}
                      onChange={(e) => change('service', e.target.value)}
                      aria-invalid={!!errors.service}
                      aria-describedby={describedBy('service')}
                    >
                      <option value="" disabled>
                        {contactCopy.fields.servicePlaceholder}
                      </option>
                      {choices.map((c) => (
                        <option key={c.value} value={c.value}>
                          {c.label}
                        </option>
                      ))}
                    </select>
                    {errorText('service')}
                  </div>
                </div>

                {asksFrequency(answers.service) ? (
                  <div className={styles.fields}>
                    <div className={styles.field}>
                      <label htmlFor={fieldId('frequency')} className={styles.label}>
                        {contactCopy.fields.frequency}
                        <span className={styles.optional}>{contactCopy.fields.optional}</span>
                      </label>
                      <select
                        id={fieldId('frequency')}
                        name="frequency"
                        value={answers.frequency}
                        onChange={(e) => change('frequency', e.target.value)}
                        aria-invalid={!!errors.frequency}
                        aria-describedby={describedBy('frequency', `${ids}-frequency-hint`)}
                      >
                        <option value="">{contactCopy.fields.frequencyPlaceholder}</option>
                        {FREQUENCIES.map((f) => (
                          <option key={f} value={f}>
                            {f}
                          </option>
                        ))}
                      </select>
                      <span id={`${ids}-frequency-hint`} className={styles.hint}>
                        {contactCopy.fields.frequencyHint}
                      </span>
                      {errorText('frequency')}
                    </div>
                  </div>
                ) : null}

                <div className={styles.field}>
                  <label htmlFor={fieldId('message')} className={styles.label}>
                    {contactCopy.fields.message}
                  </label>
                  <textarea
                    id={fieldId('message')}
                    name="message"
                    rows={5}
                    maxLength={1000}
                    required
                    value={answers.message}
                    onChange={(e) => change('message', e.target.value)}
                    aria-invalid={!!errors.message}
                    aria-describedby={describedBy('message', `${ids}-message-hint`)}
                  />
                  <span id={`${ids}-message-hint`} className={styles.hint}>
                    {contactCopy.fields.messageHint}
                  </span>
                  {errorText('message')}
                </div>

                {/* Honeypot: hidden from people and assistive tech; bots fill it in. */}
                <div className={styles.honeypot} aria-hidden="true">
                  <label>
                    Website
                    <input
                      name="website"
                      tabIndex={-1}
                      autoComplete="off"
                      value={answers.website}
                      onChange={(e) => change('website', e.target.value)}
                    />
                  </label>
                </div>

                <div className={styles.submitRow}>
                  <button
                    type="submit"
                    className={bossClassName({ lift: true })}
                    aria-disabled={submitting}
                  >
                    {submitting ? contactCopy.sending : contactCopy.send} <ArrowRight />
                  </button>
                  <p className={styles.submitNote}>{contactCopy.submitNote}</p>
                </div>

                <p className={styles.submitError} role="alert">
                  {failure ? (
                    <>
                      {contactCopy.failures[failure]} <a href={telHref}>{business.phone.display}</a>
                      .
                    </>
                  ) : null}
                </p>

                {business.privacyNote ? (
                  <p className={styles.privacy}>{business.privacyNote}</p>
                ) : (
                  <PlaceholderChip>[Privacy note — confirm]</PlaceholderChip>
                )}
              </form>
            </>
          )}
        </div>

        <NextSteps steps={steps} business={business} telHref={telHref} />
      </main>
    </div>
  );
}

// ---------- Confirmation ----------

function Done({
  result,
  name,
  headingRef,
  business,
  telHref,
  onRestart,
}: {
  result: SubmitResult;
  name: string;
  headingRef: React.RefObject<HTMLHeadingElement | null>;
  business: typeof defaultBusiness;
  telHref: string;
  onRestart: () => void;
}) {
  const live = result.mode === 'live' ? result : null;
  const copy = live ? contactCopy.done : contactCopy.demo;
  const first = firstName(name, contactCopy.done.fallbackName);
  return (
    <div className={styles.done}>
      <Sparkle motion="pop" delay=".25s" style={{ width: 48, height: 48, right: '12%', top: -6 }} />
      <Sparkle motion="pop" delay=".4s" style={{ width: 26, height: 26, right: '4%', top: 70 }} />
      <Eyebrow className={styles.eyebrow}>{copy.eyebrow}</Eyebrow>
      <h1 ref={headingRef} tabIndex={-1} className={cx('display', styles.doneTitle)}>
        {renderHeadline(copy.heading(first))}
      </h1>
      {live ? (
        <p className={styles.reference}>
          <span>{contactCopy.done.referenceLabel}</span>
          <strong>{live.reference}</strong>
        </p>
      ) : null}
      <p className={styles.doneBody}>
        {copy.body} <a href={telHref}>{business.phone.display}</a>.
      </p>
      {live ? null : (
        <div className={styles.stamp} role="note">
          {contactCopy.demo.stamp}
        </div>
      )}
      <div className={styles.doneActions}>
        <Link href="/" className={bossClassName({ lift: true })}>
          {contactCopy.done.home}
        </Link>
        <button type="button" className={ghostClassName({ size: 'flow' })} onClick={onRestart}>
          {contactCopy.done.another}
        </button>
      </div>
    </div>
  );
}

// ---------- The Boss Sheet: what happens next ----------

function NextSteps({
  steps,
  business,
  telHref,
}: {
  steps: readonly ProcessStep[];
  business: typeof defaultBusiness;
  telHref: string;
}) {
  return (
    <aside aria-label={contactCopy.sheet.label} className={styles.sheet}>
      <div className={styles.sheetHead}>
        <span className={cx('display', styles.sheetTitle)}>{contactCopy.sheet.title}</span>
        <span className={cx('accent', styles.sheetAccent)}>{contactCopy.sheet.accent}</span>
      </div>
      <ol className={styles.sheetSteps}>
        {steps.map((s, i) => (
          <li key={s.title} className={styles.sheetStep}>
            <span className={cx('display', styles.sheetNum)} aria-hidden="true">
              {i + 1}
            </span>
            <span className={styles.sheetStepText}>
              <span className={styles.sheetStepTitle}>{s.title}</span>
              <span className={styles.sheetStepBody}>{s.body}</span>
            </span>
          </li>
        ))}
      </ol>
      <div className={styles.sheetFoot}>
        <p className={styles.sheetNote}>{contactCopy.sheet.note}</p>
        {business.quoteResponseTime ? (
          <span className={styles.sheetCall}>
            {contactCopy.sheet.replies(business.quoteResponseTime)}
          </span>
        ) : null}
        <span className={styles.sheetCall}>
          {contactCopy.sheet.questions} <a href={telHref}>{business.phone.display}</a>
        </span>
      </div>
    </aside>
  );
}
