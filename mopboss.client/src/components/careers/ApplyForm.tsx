'use client';

import Image from 'next/image';
import Link from 'next/link';
import { useEffect, useId, useRef, useState, type FormEvent, type ReactNode } from 'react';
import logo from '@/assets/brand/mopboss-logo.png';
import { ArrowRight, Eyebrow, Sparkle, renderHeadline } from '@/components/ui';
import { bossClassName } from '@/components/ui/Button';
import styles from '@/components/contact/ContactForm.module.css';
import { brand, business as defaultBusiness, nav, telHref as defaultTelHref } from '@/content';
import { careersCopy as copy } from '@/content/careers';
import {
  APPLICATION_FIELD_ORDER,
  AVAILABILITIES,
  CONTACT_METHODS,
  EXPERIENCE_LEVELS,
  emptyApplication,
  submitApplication,
  toApplicationPayload,
  validateApplication,
  type ApplicationAnswers,
  type ApplicationErrors,
  type ApplicationFailure,
  type ApplicationField,
} from '@/lib/careers/form';
import { firstName } from '@/lib/contact/form';
import { newIdempotencyKey } from '@/lib/contact/idempotency';

const cx = (...parts: Array<string | false | undefined>) => parts.filter(Boolean).join(' ');

type Done = { mode: 'live'; reference: string } | { mode: 'demo' };

export type ApplyFormProps = { business?: typeof defaultBusiness; telHref?: string };

/** One page, one form: contact details, availability, experience, transportation, and a few words. */
export function ApplyForm({
  business = defaultBusiness,
  telHref = defaultTelHref,
}: ApplyFormProps) {
  const [answers, setAnswers] = useState<ApplicationAnswers>(emptyApplication);
  const [attempted, setAttempted] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [failure, setFailure] = useState<ApplicationFailure | null>(null);
  const [done, setDone] = useState<Done | null>(null);
  const keyRef = useRef<string | null>(null);
  const formRef = useRef<HTMLFormElement>(null);
  const doneHeadingRef = useRef<HTMLHeadingElement>(null);
  const mounted = useRef(true);
  const ids = useId();

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);
  useEffect(() => {
    if (done) doneHeadingRef.current?.focus();
  }, [done]);

  const errors: ApplicationErrors = attempted ? validateApplication(answers) : {};
  const errorCount = Object.keys(errors).length;
  const fieldId = (f: ApplicationField) => `${ids}-${f}`;
  const errorId = (f: ApplicationField) => `${ids}-${f}-error`;

  const change = <F extends ApplicationField>(field: F, value: ApplicationAnswers[F]) => {
    if (submitting) return;
    setAnswers((a) => (a[field] === value ? a : { ...a, [field]: value }));
    keyRef.current = null; // new details, new application
    setFailure(null);
  };

  const focusField = (field: ApplicationField) => {
    const el =
      field === 'preferredContact' || field === 'hasTransportation'
        ? formRef.current?.querySelector<HTMLInputElement>(`input[name="${field}"]`)
        : (document.getElementById(fieldId(field)) as HTMLElement | null);
    el?.focus();
  };

  const onSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (submitting) return;
    setAttempted(true);
    const problems = validateApplication(answers);
    const first = APPLICATION_FIELD_ORDER.find((f) => problems[f]);
    if (first) {
      setFailure(null);
      requestAnimationFrame(() => focusField(first));
      return;
    }
    keyRef.current ??= newIdempotencyKey();
    setSubmitting(true);
    setFailure(null);
    const outcome = await submitApplication(toApplicationPayload(answers), keyRef.current);
    if (!mounted.current) return;
    setSubmitting(false);
    if (outcome.ok) {
      setDone(
        outcome.mode === 'live' ? { mode: 'live', reference: outcome.reference } : { mode: 'demo' },
      );
      return;
    }
    if (outcome.failure === 'conflict') keyRef.current = null;
    setFailure(outcome.failure);
  };

  const errorText = (field: ApplicationField) => {
    const problem = errors[field];
    if (!problem) return null;
    const text =
      problem === 'invalid'
        ? copy.errors.invalid
        : field === 'email' && problem === 'needed'
          ? copy.errors.emailNeeded
          : copy.errors[field as keyof typeof copy.errors];
    return (
      <span id={errorId(field)} className={styles.fieldError}>
        {text as string}
      </span>
    );
  };
  const describedBy = (field: ApplicationField, hint?: string) =>
    [hint, errors[field] ? errorId(field) : undefined].filter(Boolean).join(' ') || undefined;

  const select = (
    field: 'availability' | 'experience',
    label: string,
    options: readonly string[],
  ) => (
    <div className={styles.field}>
      <label htmlFor={fieldId(field)} className={styles.label}>
        {label}
      </label>
      <select
        id={fieldId(field)}
        name={field}
        required
        value={answers[field]}
        onChange={(e) => change(field, e.target.value)}
        aria-invalid={!!errors[field]}
        aria-describedby={describedBy(field)}
      >
        <option value="" disabled>
          {copy.fields.choose}
        </option>
        {options.map((o) => (
          <option key={o} value={o}>
            {o}
          </option>
        ))}
      </select>
      {errorText(field)}
    </div>
  );

  const radios = (
    field: 'preferredContact' | 'hasTransportation',
    legend: string,
    options: ReadonlyArray<[string, string]>,
  ): ReactNode => (
    <fieldset
      className={styles.methods}
      aria-invalid={!!errors[field]}
      aria-describedby={describedBy(field)}
    >
      <legend>{legend}</legend>
      <div className={styles.methodCards}>
        {options.map(([value, label]) => {
          const on = answers[field] === value;
          return (
            <label
              key={value}
              className={cx(
                styles.method,
                on && styles.methodOn,
                !!errors[field] && styles.methodInvalid,
              )}
            >
              <input
                type="radio"
                name={field}
                value={value}
                checked={on}
                required
                onChange={() => change(field, value as never)}
              />
              <span>{label}</span>
              <span className={styles.dot} aria-hidden="true" />
            </label>
          );
        })}
      </div>
      {errorText(field)}
    </fieldset>
  );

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
              {copy.exit}
            </Link>
          </div>
        </div>
      </header>

      <main id="main" tabIndex={-1} className={cx(styles.wrap, styles.main)}>
        <noscript>
          <p className={styles.noscript}>
            {copy.noScript} <a href={telHref}>{business.phone.display}</a>.
          </p>
        </noscript>

        <div className={styles.formCol}>
          {done ? (
            <div className={styles.done}>
              <Sparkle
                motion="pop"
                delay=".25s"
                style={{ width: 48, height: 48, right: '12%', top: -6 }}
              />
              <Eyebrow className={styles.eyebrow}>
                {done.mode === 'live' ? copy.done.eyebrow : copy.demo.eyebrow}
              </Eyebrow>
              <h1 ref={doneHeadingRef} tabIndex={-1} className={cx('display', styles.doneTitle)}>
                {renderHeadline(
                  (done.mode === 'live' ? copy.done : copy.demo).heading(
                    firstName(answers.name, copy.done.fallbackName),
                  ),
                )}
              </h1>
              {done.mode === 'live' ? (
                <p className={styles.reference}>
                  <span>{copy.done.referenceLabel}</span>
                  <strong>{done.reference}</strong>
                </p>
              ) : null}
              <p className={styles.doneBody}>
                {done.mode === 'live' ? copy.done.body : copy.demo.body}{' '}
                <a href={telHref}>{business.phone.display}</a>.
              </p>
              <div className={styles.doneActions}>
                <Link href="/" className={bossClassName({ lift: true })}>
                  {copy.done.home}
                </Link>
              </div>
            </div>
          ) : (
            <>
              <div className={styles.head}>
                <Eyebrow className={styles.eyebrow}>{copy.eyebrow}</Eyebrow>
                <h1 className={cx('display', styles.title)}>{renderHeadline(copy.heading)}</h1>
                <p className={styles.lead}>{copy.lead}</p>
              </div>

              <form
                ref={formRef}
                className={styles.form}
                onSubmit={onSubmit}
                noValidate
                aria-label={copy.formLabel}
                aria-busy={submitting}
              >
                <p role="alert" className={errorCount ? styles.errorSummary : 'visually-hidden'}>
                  {errorCount ? copy.errorSummary(errorCount) : ''}
                </p>

                <div className={styles.fields}>
                  <div className={styles.field}>
                    <label htmlFor={fieldId('name')} className={styles.label}>
                      {copy.fields.name}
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
                  <div className={styles.field}>
                    <label htmlFor={fieldId('location')} className={styles.label}>
                      {copy.fields.location}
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
                      aria-describedby={describedBy('location')}
                    />
                    {errorText('location')}
                  </div>
                </div>

                <div className={styles.fields}>
                  <div className={styles.field}>
                    <label htmlFor={fieldId('phone')} className={styles.label}>
                      {copy.fields.phone}
                    </label>
                    <input
                      id={fieldId('phone')}
                      name="phone"
                      type="tel"
                      inputMode="tel"
                      autoComplete="tel"
                      maxLength={30}
                      required
                      value={answers.phone}
                      onChange={(e) => change('phone', e.target.value)}
                      aria-invalid={!!errors.phone}
                      aria-describedby={describedBy('phone')}
                    />
                    {errorText('phone')}
                  </div>
                  <div className={styles.field}>
                    <label htmlFor={fieldId('email')} className={styles.label}>
                      {copy.fields.email}
                      <span className={styles.optional}>
                        {answers.preferredContact === 'Email'
                          ? copy.fields.needed
                          : copy.fields.optional}
                      </span>
                    </label>
                    <input
                      id={fieldId('email')}
                      name="email"
                      type="email"
                      inputMode="email"
                      autoComplete="email"
                      maxLength={254}
                      value={answers.email}
                      onChange={(e) => change('email', e.target.value)}
                      aria-invalid={!!errors.email}
                      aria-describedby={describedBy('email')}
                    />
                    {errorText('email')}
                  </div>
                </div>

                {radios(
                  'preferredContact',
                  copy.fields.preferredContact,
                  CONTACT_METHODS.map((m) => [m, copy.fields.methods[m]]),
                )}

                <div className={styles.fields}>
                  {select('availability', copy.fields.availability, AVAILABILITIES)}
                  {select('experience', copy.fields.experience, EXPERIENCE_LEVELS)}
                </div>

                {radios('hasTransportation', copy.fields.transportation, [
                  ['yes', copy.fields.yes],
                  ['no', copy.fields.no],
                ])}

                <div className={styles.field}>
                  <label htmlFor={fieldId('about')} className={styles.label}>
                    {copy.fields.about}
                  </label>
                  <textarea
                    id={fieldId('about')}
                    name="about"
                    rows={5}
                    maxLength={2000}
                    required
                    value={answers.about}
                    onChange={(e) => change('about', e.target.value)}
                    aria-invalid={!!errors.about}
                    aria-describedby={describedBy('about', `${ids}-about-hint`)}
                  />
                  <span id={`${ids}-about-hint`} className={styles.hint}>
                    {copy.fields.aboutHint}
                  </span>
                  {errorText('about')}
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
                    {submitting ? copy.sending : copy.send} <ArrowRight />
                  </button>
                </div>

                <p className={styles.submitError} role="alert">
                  {failure ? (
                    <>
                      {copy.failures[failure]} <a href={telHref}>{business.phone.display}</a>.
                    </>
                  ) : null}
                </p>

                <p className={styles.privacy}>{copy.privacy}</p>
              </form>
            </>
          )}
        </div>

        <aside aria-label={copy.sheet.label} className={styles.sheet}>
          <div className={styles.sheetHead}>
            <span className={cx('display', styles.sheetTitle)}>{copy.sheet.title}</span>
            <span className={cx('accent', styles.sheetAccent)}>{copy.sheet.accent}</span>
          </div>
          <ol className={styles.sheetSteps}>
            {copy.sheet.steps.map((s, i) => (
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
            <span className={styles.sheetCall}>
              {copy.sheet.questions} <a href={telHref}>{business.phone.display}</a>
            </span>
          </div>
        </aside>
      </main>
    </div>
  );
}
