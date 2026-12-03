'use client';

import { useMemo, useRef, useState } from 'react';
import { RichText } from '@/components/content/RichText';
import type { Headline } from '@/components/ui/Type';
import * as barrel from '@/content';
import { documents, getPath, headlineToMarker, isFact, type FieldDef } from '@/content/editing';
import { seo } from '@/content/seo';
import { Icon } from '../icons';
import { Field, Notice, Sheet, Button, cx, s } from '../ui';
import { PublishBar } from './PublishBar';
import { confirmLeave, useDocument } from './useDocument';

const BASE = { ...barrel, seo };
type Body = { fields: Record<string, string> };

/** What the website shows when nothing has been changed. */
export function defaultValue(def: FieldDef): string {
  if (def.path === 'business.addressVisibility') return 'none';
  const v = getPath(BASE, def.path);
  if (def.type === 'heading' && Array.isArray(v)) return headlineToMarker(v as Headline);
  return v == null ? '' : String(v);
}

const SELECT_EMPTY: Record<string, string> = {
  'business.quoteResponseTime': "Don't say",
  'business.priceRange': 'Not set',
};

/**
 * Edits one area of website content (Homepage, About, Business info, Search & sharing) from
 * the shared field list. Only fields that differ from the original wording are saved.
 */
export function FieldsEditor({ docKey, intro }: { docKey: string; intro?: React.ReactNode }) {
  const def = documents[docKey];
  const allFields = useMemo(() => def.sections.flatMap((sec) => sec.fields), [def]);
  const defaults = useMemo(
    () => Object.fromEntries(allFields.map((f) => [f.path, defaultValue(f)])),
    [allFields],
  );
  const { doc, error, conflict, dirty, setDirty, load, saveDraft, publish, discard, restore } =
    useDocument<Body>(docKey);
  const [edits, setEdits] = useState<Record<string, string> | null>(null);
  const [section, setSection] = useState(def.sections[0].id);
  const saved = (doc?.draft ?? doc?.published)?.body.fields ?? {};
  const values: Record<string, string> = { ...defaults, ...saved, ...(edits ?? {}) };

  if (error) return <Notice tone="bad">{error}</Notice>;
  if (!doc) return <div className={s.skeleton} />;

  const change = (path: string, value: string) => {
    setEdits((e) => ({ ...(e ?? {}), [path]: value }));
    setDirty(true);
  };
  const body = (): Body => ({
    fields: Object.fromEntries(
      allFields
        .filter((f) => values[f.path] !== defaults[f.path])
        .map((f) => [f.path, values[f.path]]),
    ),
  });
  const reset = () => setEdits(null);
  const sec = def.sections.find((x) => x.id === section) ?? def.sections[0];
  const fields = sec.fields.filter(
    (f) =>
      !f.path.startsWith('business.address.') ||
      (values['business.addressVisibility'] ?? 'none') !== 'none',
  );

  return (
    <>
      {intro}
      <div className={s.editor}>
        <nav className={s.card} aria-label="Sections">
          <ul className={s.sections}>
            {def.sections.map((x) => (
              <li key={x.id}>
                <button
                  type="button"
                  aria-current={x.id === section ? 'true' : undefined}
                  onClick={() => setSection(x.id)}
                >
                  {x.label}
                  {x.fields.some((f) => edits && f.path in edits) && (
                    <span className={s.edited} title="Changed" />
                  )}
                </button>
              </li>
            ))}
          </ul>
        </nav>
        <section className={cx(s.card, s.pad)} aria-labelledby="sec-h">
          <div className={s.cardHead}>
            <h2 id="sec-h">{sec.label}</h2>
          </div>
          {fields.map((f) => (
            <FieldInput
              key={f.path}
              def={f}
              value={values[f.path]}
              original={defaults[f.path]}
              onChange={(v) => change(f.path, v)}
            />
          ))}
        </section>
      </div>
      <PublishBar
        docKey={docKey}
        doc={doc}
        dirty={dirty}
        conflict={conflict}
        previewPage={def.page}
        onSave={async () => {
          const next = await saveDraft(body());
          if (next) reset();
          return next;
        }}
        onPublish={publish}
        onDiscard={async () => {
          await discard();
          reset();
        }}
        onRestore={async (v) => {
          await restore(v);
          reset();
        }}
        onReload={() => {
          if (!confirmLeave()) return;
          reset();
          load();
        }}
      />
    </>
  );
}

function FieldInput({
  def,
  value,
  original,
  onChange,
}: {
  def: FieldDef;
  value: string;
  original: string;
  onChange: (v: string) => void;
}) {
  const fact = isFact(def.path);
  const hint =
    def.hint ??
    (!fact && def.type !== 'select' ? 'Leave empty to use the original wording.' : undefined);
  const count = def.max ? { value: value.length, max: def.max } : undefined;
  const placeholder = !fact ? original : def.type === 'url' ? 'https://' : 'Not set yet';

  if (def.type === 'rich')
    return <RichField def={def} value={value} onChange={onChange} hint={hint} />;
  if (def.type === 'select') {
    const labels =
      def.optionLabels ?? def.options!.map((o) => o || SELECT_EMPTY[def.path] || 'Not set');
    return (
      <Field label={def.label} hint={hint}>
        {(p) => (
          <select
            {...p}
            className={s.input}
            value={value}
            onChange={(e) => onChange(e.target.value)}
          >
            {def.options!.map((o, i) => (
              <option key={o} value={o}>
                {labels[i]}
              </option>
            ))}
          </select>
        )}
      </Field>
    );
  }
  return (
    <Field
      label={def.label}
      hint={
        def.type === 'heading' ? (
          <>
            Put <b>*stars*</b> around the words that should be pink.{' '}
            {value.includes('*') && <HeadingPreview text={value} />}
          </>
        ) : (
          hint
        )
      }
      count={count}
    >
      {(p) =>
        def.type === 'multiline' ? (
          <textarea
            {...p}
            className={s.input}
            value={value}
            placeholder={placeholder}
            onChange={(e) => onChange(e.target.value)}
          />
        ) : (
          <input
            {...p}
            className={s.input}
            value={value}
            placeholder={placeholder}
            type={
              def.type === 'email'
                ? 'email'
                : def.type === 'url'
                  ? 'url'
                  : def.type === 'phone'
                    ? 'tel'
                    : 'text'
            }
            inputMode={
              def.type === 'phone'
                ? 'tel'
                : def.type === 'email'
                  ? 'email'
                  : def.type === 'url'
                    ? 'url'
                    : undefined
            }
            onChange={(e) => onChange(e.target.value)}
          />
        )
      }
    </Field>
  );
}

function HeadingPreview({ text }: { text: string }) {
  const m = /^([\s\S]*?)\*([\s\S]+?)\*([\s\S]*)$/.exec(text);
  if (!m) return null;
  return (
    <span className={s.headingPreview}>
      Preview: {m[1]}
      <i className={s.accent}>{m[2]}</i>
      {m[3]}
    </span>
  );
}

function RichField({
  def,
  value,
  onChange,
  hint,
}: {
  def: FieldDef;
  value: string;
  onChange: (v: string) => void;
  hint?: string;
}) {
  const ref = useRef<HTMLTextAreaElement>(null);
  const [linking, setLinking] = useState<{ start: number; end: number } | null>(null);
  const wrap = (marker: string) => {
    const el = ref.current;
    if (!el) return;
    const { selectionStart: a, selectionEnd: b } = el;
    const chosen = value.slice(a, b) || 'text';
    onChange(value.slice(0, a) + marker + chosen + marker + value.slice(b));
    requestAnimationFrame(() => {
      el.focus();
      el.setSelectionRange(a + marker.length, a + marker.length + chosen.length);
    });
  };
  return (
    <Field
      label={def.label}
      hint={hint}
      count={def.max ? { value: value.length, max: def.max } : undefined}
    >
      {(p) => (
        <div className={s.rte}>
          <div className={s.rteBar} role="toolbar" aria-label="Formatting">
            <button type="button" onClick={() => wrap('**')} aria-label="Bold">
              <b>B</b>
            </button>
            <button type="button" onClick={() => wrap('*')} aria-label="Italic">
              <i>I</i>
            </button>
            <button
              type="button"
              onClick={() =>
                ref.current &&
                setLinking({ start: ref.current.selectionStart, end: ref.current.selectionEnd })
              }
              aria-label="Add a link"
            >
              <Icon name="ext" size={16} />
            </button>
            <span className={s.rteNote}>
              Bold, italic and links only. Blank line = new paragraph.
            </span>
          </div>
          <textarea
            {...p}
            ref={ref}
            className={s.rteText}
            value={value}
            placeholder="Not written yet"
            onChange={(e) => onChange(e.target.value)}
          />
          {value.trim() && (
            <div className={s.rtePreview} aria-label="How it will look">
              <RichText text={value} />
            </div>
          )}
          {linking && (
            <LinkSheet
              text={value.slice(linking.start, linking.end)}
              onClose={() => setLinking(null)}
              onAdd={(label, href) => {
                onChange(
                  `${value.slice(0, linking.start)}[${label}](${href})${value.slice(linking.end)}`,
                );
                setLinking(null);
              }}
            />
          )}
        </div>
      )}
    </Field>
  );
}

const PAGES: Array<[string, string]> = [
  ['/contact', 'Get in Touch'],
  ['/services', 'Services'],
  ['/about', 'About'],
  ['/gallery', 'Before & after'],
  ['/', 'Homepage'],
];

function LinkSheet({
  text,
  onClose,
  onAdd,
}: {
  text: string;
  onClose: () => void;
  onAdd: (label: string, href: string) => void;
}) {
  const [label, setLabel] = useState(text || '');
  const [kind, setKind] = useState<'page' | 'phone' | 'email'>('page');
  const [page, setPage] = useState('/contact');
  const [other, setOther] = useState('');
  const href =
    kind === 'page'
      ? page
      : kind === 'phone'
        ? `tel:${other.replace(/[^\d+]/g, '')}`
        : `mailto:${other.trim()}`;
  const valid =
    label.trim() &&
    (kind === 'page' ||
      (kind === 'phone'
        ? other.replace(/\D/g, '').length >= 7
        : /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(other.trim())));
  return (
    <Sheet
      title="Add a link"
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="primary" disabled={!valid} onClick={() => onAdd(label.trim(), href)}>
            Add link
          </Button>
        </>
      }
    >
      <Field label="Words to show">
        {(p) => (
          <input
            {...p}
            className={s.input}
            value={label}
            onChange={(e) => setLabel(e.target.value)}
          />
        )}
      </Field>
      <fieldset className={s.fieldset}>
        <legend className={s.label} style={{ marginBottom: 6 }}>
          Link to
        </legend>
        <div className={s.radioCards}>
          {(['page', 'phone', 'email'] as const).map((k) => (
            <label key={k}>
              <input type="radio" name="kind" checked={kind === k} onChange={() => setKind(k)} />{' '}
              <span>
                {k === 'page'
                  ? 'A page of your website'
                  : k === 'phone'
                    ? 'A phone number'
                    : 'An email address'}
              </span>
            </label>
          ))}
        </div>
      </fieldset>
      {kind === 'page' ? (
        <Field label="Page">
          {(p) => (
            <select
              {...p}
              className={s.input}
              value={page}
              onChange={(e) => setPage(e.target.value)}
            >
              {PAGES.map(([v, l]) => (
                <option key={v} value={v}>
                  {l}
                </option>
              ))}
            </select>
          )}
        </Field>
      ) : (
        <Field label={kind === 'phone' ? 'Phone number' : 'Email address'}>
          {(p) => (
            <input
              {...p}
              className={s.input}
              value={other}
              inputMode={kind === 'phone' ? 'tel' : 'email'}
              onChange={(e) => setOther(e.target.value)}
            />
          )}
        </Field>
      )}
      <p className={cx(s.tiny, s.muted)} style={{ marginTop: 10 }}>
        Links can only go to your own pages, a phone number or an email address.
      </p>
    </Sheet>
  );
}
