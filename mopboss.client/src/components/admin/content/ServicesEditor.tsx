'use client';

import { useState } from 'react';
import { services as builtIn } from '@/content/services';
import type { PublishedService } from '@/content/site';
import { AdminShell } from '../AdminShell';
import { Icon } from '../icons';
import { Button, Field, Notice, PageHead, Sheet, Toggle, cx, s, useUi } from '../ui';
import { PublishBar } from './PublishBar';
import { confirmLeave, useDocument } from './useDocument';

type Body = { items: PublishedService[] };

const ICONS: Array<[PublishedService['icon'], string]> = [
  ['home', 'House'],
  ['bucket', 'Bucket'],
  ['key', 'Key'],
  ['repeat', 'Repeat'],
  ['gem', 'Gem'],
];
const GROUNDS: Array<[PublishedService['ground'], string]> = [
  ['white', 'White'],
  ['blush', 'Soft pink'],
  ['ink', 'Black'],
  ['pink', 'Hot pink'],
];

/** What the website shows before Linda publishes her own list. */
const BUILT_IN: PublishedService[] = builtIn.map((x) => ({
  key: x.slug,
  name: x.name,
  offered: true,
  summary: x.summary,
  tagline: x.tagline,
  description: x.description,
  goodFor: [...x.goodFor],
  quoteHint: x.quoteHint,
  icon: x.icon,
  ground: x.ground,
  inclusions: x.inclusions ? [...x.inclusions] : [],
  pricing: x.pricing ?? '',
}));

/** A stable id from the name; never changes afterwards, so quote history stays linked. */
function newKey(name: string, taken: Set<string>): string {
  const base =
    name
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, '-')
      .replace(/^-+|-+$/g, '')
      .slice(0, 32) || 'service';
  let key = base.length >= 2 ? base : `${base}-service`;
  for (let i = 2; taken.has(key); i++) key = `${base}-${i}`;
  return key;
}

export function ServicesPage() {
  return (
    <AdminShell title="Services">
      <PageHead
        title="Services"
        sub="What you offer, in the order it appears on your website and in the contact form."
      />
      <ServicesEditor />
    </AdminShell>
  );
}

function ServicesEditor() {
  const { doc, error, conflict, dirty, setDirty, load, saveDraft, publish, discard, restore } =
    useDocument<Body>('services');
  const [items, setItems] = useState<PublishedService[] | null>(null);
  const [editing, setEditing] = useState<PublishedService | null>(null);
  const { confirm } = useUi();

  if (error) return <Notice tone="bad">{error}</Notice>;
  if (!doc) return <div className={s.skeleton} />;

  const current = items ?? (doc.draft ?? doc.published)?.body.items ?? BUILT_IN;
  const publishedKeys = new Set((doc.published?.body.items ?? BUILT_IN).map((x) => x.key));
  const offeredCount = current.filter((x) => x.offered).length;

  const put = (next: PublishedService[]) => {
    setItems(next);
    setDirty(true);
  };
  const move = (i: number, by: -1 | 1) => {
    const next = [...current];
    [next[i], next[i + by]] = [next[i + by], next[i]];
    put(next);
  };

  return (
    <>
      <div className={s.row} style={{ marginBottom: 12 }}>
        <Button
          variant="primary"
          icon="plus"
          disabled={current.length >= 12}
          onClick={() =>
            setEditing({
              key: '',
              name: '',
              offered: true,
              summary: '',
              tagline: '',
              description: '',
              goodFor: [],
              quoteHint: '',
              icon: 'home',
              ground: 'white',
              inclusions: [],
              pricing: '',
            })
          }
        >
          New service
        </Button>
      </div>

      <ul className={cx(s.list, s.card)}>
        {current.map((x, i) => (
          <li key={x.key} className={s.item}>
            <span className={s.grow} style={{ minWidth: 180 }}>
              <b className={s.ink}>{x.name}</b>
              <div className={cx(s.tiny, s.muted)}>{x.summary}</div>
            </span>
            <span className={cx(s.chip, x.offered ? s.ok : s.quiet)}>
              {x.offered ? 'Offered' : 'Hidden'}
            </span>
            <span className={s.row} style={{ gap: 4 }}>
              <button
                type="button"
                className={cx(s.iconBtn, s.iconBtnSm)}
                aria-label={`Move ${x.name} up`}
                disabled={i === 0}
                onClick={() => move(i, -1)}
              >
                <Icon name="up" />
              </button>
              <button
                type="button"
                className={cx(s.iconBtn, s.iconBtnSm)}
                aria-label={`Move ${x.name} down`}
                disabled={i === current.length - 1}
                onClick={() => move(i, 1)}
              >
                <Icon name="down" />
              </button>
            </span>
            <Button small onClick={() => setEditing(x)}>
              Edit
            </Button>
            {!publishedKeys.has(x.key) && (
              <Button
                small
                variant="danger"
                onClick={async () => {
                  if (
                    await confirm({
                      title: `Remove ${x.name}?`,
                      body: "It hasn't been published, so nothing on your website changes.",
                      confirm: 'Remove',
                      danger: true,
                    })
                  )
                    put(current.filter((y) => y.key !== x.key));
                }}
              >
                Remove
              </Button>
            )}
          </li>
        ))}
      </ul>
      <p className={cx(s.small, s.muted)} style={{ marginTop: 12 }}>
        To stop offering a published service, edit it and switch off &quot;Offer this service&quot;.
        It disappears from the website and the contact form, and past inquiries keep its name.
      </p>

      {editing && (
        <ServiceSheet
          value={editing}
          isNew={!editing.key}
          lastOffered={editing.offered && offeredCount === 1}
          names={current.filter((x) => x.key !== editing.key).map((x) => x.name.toLowerCase())}
          onClose={() => setEditing(null)}
          onSave={(x) => {
            if (!x.key) {
              const saved = { ...x, key: newKey(x.name, new Set(current.map((y) => y.key))) };
              put([...current, saved]);
            } else put(current.map((y) => (y.key === x.key ? x : y)));
            setEditing(null);
          }}
        />
      )}

      <PublishBar
        docKey="services"
        idleLabel="Built-in services"
        doc={doc}
        dirty={dirty}
        conflict={conflict}
        previewPage="/services"
        onSave={async () => {
          const next = await saveDraft({ items: current });
          if (next) setItems(null);
          return next;
        }}
        onPublish={publish}
        onDiscard={async () => {
          await discard();
          setItems(null);
        }}
        onRestore={async (v) => {
          await restore(v);
          setItems(null);
        }}
        onReload={() => {
          if (!confirmLeave()) return;
          setItems(null);
          load();
        }}
      />
    </>
  );
}

const lines = (text: string) =>
  text
    .split('\n')
    .map((l) => l.trim())
    .filter(Boolean);

function ServiceSheet({
  value,
  isNew,
  lastOffered,
  names,
  onClose,
  onSave,
}: {
  value: PublishedService;
  isNew: boolean;
  lastOffered: boolean;
  names: string[];
  onClose: () => void;
  onSave: (x: PublishedService) => void;
}) {
  const [x, setX] = useState(value);
  const [goodFor, setGoodFor] = useState(value.goodFor.join('\n'));
  const [inclusions, setInclusions] = useState(value.inclusions.join('\n'));
  const set = <K extends keyof PublishedService>(k: K, v: PublishedService[K]) =>
    setX((p) => ({ ...p, [k]: v }));
  const good = lines(goodFor);
  const incl = lines(inclusions);
  const problem = !x.name.trim()
    ? 'Give the service a name.'
    : names.includes(x.name.trim().toLowerCase())
      ? 'Another service already has this name.'
      : !x.summary.trim()
        ? 'Write a short description.'
        : !x.quoteHint.trim()
          ? 'Write the short hint.'
          : good.length > 4 || good.some((g) => g.length > 30)
            ? 'Good for: up to 4 lines of 30 characters.'
            : incl.length > 12 || incl.some((g) => g.length > 100)
              ? "What's included: up to 12 lines of 100 characters."
              : null;

  const text = (
    k: 'name' | 'summary' | 'tagline' | 'quoteHint' | 'pricing',
    label: string,
    max: number,
    hint?: string,
  ) => (
    <Field label={label} hint={hint} count={{ value: x[k].length, max }}>
      {(p) => (
        <input
          {...p}
          className={s.input}
          maxLength={max}
          value={x[k]}
          onChange={(e) => set(k, e.target.value)}
        />
      )}
    </Field>
  );

  return (
    <Sheet
      title={isNew ? 'New service' : x.name || 'Service'}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button
            variant="primary"
            disabled={!!problem}
            onClick={() =>
              onSave({
                ...x,
                name: x.name.trim(),
                summary: x.summary.trim(),
                tagline: x.tagline.trim(),
                description: x.description.trim(),
                quoteHint: x.quoteHint.trim(),
                pricing: x.pricing.trim(),
                goodFor: good,
                inclusions: incl,
              })
            }
          >
            Done
          </Button>
        </>
      }
    >
      <Toggle
        label="Offer this service"
        checked={x.offered}
        disabled={lastOffered}
        onChange={(v) => set('offered', v)}
      />
      <p className={cx(s.tiny, s.muted)} style={{ margin: '6px 0 14px' }}>
        {lastOffered
          ? 'This is the only service on offer, so it has to stay on.'
          : 'Switched off, it disappears from your website and the contact form.'}
      </p>
      {text(
        'name',
        'Name',
        40,
        isNew ? undefined : 'Past inquiries keep the name they were sent with.',
      )}
      {text('summary', 'Short description', 140, 'Homepage menu and the top of its section.')}
      {text('quoteHint', 'Short hint', 40, 'A few words that sum the service up.')}
      {text('tagline', 'Tagline', 60, 'Optional. The pink line on the services page.')}
      <Field
        label="Description"
        hint="Optional. The paragraph on the services page."
        count={{ value: x.description.length, max: 400 }}
      >
        {(p) => (
          <textarea
            {...p}
            className={s.input}
            maxLength={400}
            value={x.description}
            onChange={(e) => set('description', e.target.value.replace(/\n/g, ' '))}
          />
        )}
      </Field>
      <Field label="Good for" hint="Up to 4 short lines, one per line.">
        {(p) => (
          <textarea
            {...p}
            className={s.input}
            rows={4}
            value={goodFor}
            onChange={(e) => setGoodFor(e.target.value)}
          />
        )}
      </Field>
      <Field label="What's included" hint="Optional. One item per line, up to 12.">
        {(p) => (
          <textarea
            {...p}
            className={s.input}
            rows={5}
            value={inclusions}
            onChange={(e) => setInclusions(e.target.value)}
          />
        )}
      </Field>
      {text(
        'pricing',
        'Your pricing notes',
        120,
        'Private reminder for you. Never shown on the website: every home is quoted in person.',
      )}
      <div className={cx(s.grid)} style={{ gridTemplateColumns: '1fr 1fr', gap: 12 }}>
        <Field label="Icon">
          {(p) => (
            <select
              {...p}
              className={s.input}
              value={x.icon}
              onChange={(e) => set('icon', e.target.value as PublishedService['icon'])}
            >
              {ICONS.map(([k, l]) => (
                <option key={k} value={k}>
                  {l}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field label="Section colour">
          {(p) => (
            <select
              {...p}
              className={s.input}
              value={x.ground}
              onChange={(e) => set('ground', e.target.value as PublishedService['ground'])}
            >
              {GROUNDS.map(([k, l]) => (
                <option key={k} value={k}>
                  {l}
                </option>
              ))}
            </select>
          )}
        </Field>
      </div>
      {problem && (
        <p className={cx(s.tiny, s.muted)} role="status" style={{ marginTop: 10 }}>
          {problem}
        </p>
      )}
    </Sheet>
  );
}
