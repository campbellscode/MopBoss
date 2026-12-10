'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import { api, errorText } from '../api';
import { AdminShell } from '../AdminShell';
import { Icon } from '../icons';
import { useSession } from '../session';
import { Button, Field, Notice, PageHead, Sheet, cx, s, useUi, when } from '../ui';
import { FieldsEditor } from './FieldsEditor';
import { PublishBar } from './PublishBar';
import { confirmLeave, useDocument } from './useDocument';

function Tabs({
  tabs,
  current,
  onChange,
}: {
  tabs: Array<[string, string]>;
  current: string;
  onChange: (k: string) => void;
}) {
  return (
    <div className={s.pills} role="tablist" aria-label="Choose what to edit">
      {tabs.map(([k, l]) => (
        <button
          key={k}
          type="button"
          role="tab"
          aria-selected={current === k}
          onClick={() => current !== k && confirmLeave() && onChange(k)}
        >
          {l}
        </button>
      ))}
    </div>
  );
}

// ------------------------------------------------------------------ website pages
export function WebsitePagesPage() {
  const [tab, setTab] = useState('home');
  return (
    <AdminShell title="Website pages">
      <PageHead
        title="Website pages"
        sub="Change the words on your website. Nothing goes live until you press Publish."
      >
        <Tabs
          tabs={[
            ['home', 'Homepage'],
            ['about', 'About'],
            ['seo', 'Search & sharing'],
          ]}
          current={tab}
          onChange={setTab}
        />
      </PageHead>
      <FieldsEditor key={tab} docKey={tab} />
    </AdminShell>
  );
}

// ------------------------------------------------------------------ business info + announcements
export function BusinessPage() {
  const [tab, setTab] = useState('business');
  return (
    <AdminShell title="Business info">
      <PageHead
        title={tab === 'business' ? 'Business info' : 'Announcements'}
        sub={
          tab === 'business'
            ? "Shown in the footer, contact sections and search results. Leave anything empty that you don't want to share."
            : 'A short banner across the top of your website, for a set time.'
        }
      >
        <Tabs
          tabs={[
            ['business', 'Business info'],
            ['announcements', 'Announcements'],
          ]}
          current={tab}
          onChange={setTab}
        />
      </PageHead>
      {tab === 'business' ? (
        <FieldsEditor
          key="business"
          docKey="business"
          intro={
            <div style={{ marginBottom: 14 }}>
              <Notice tone="info" icon="bell">
                New customer inquiries are emailed to an address set on the server, so it can&apos;t
                be changed by mistake here. To change it, ask whoever looks after your website.
              </Notice>
            </div>
          }
        />
      ) : (
        <AnnouncementsEditor />
      )}
    </AdminShell>
  );
}

type Announcement = {
  id: string;
  message: string;
  link: 'quote' | 'services' | 'none';
  startsAt: string;
  endsAt: string;
};
type AnnBody = { items: Announcement[] };
const LINK_LABELS = { quote: 'Quote page', services: 'Services page', none: 'No link' };
const dateInput = (iso: string) => {
  const d = new Date(iso);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
};

function AnnouncementsEditor() {
  const { doc, error, conflict, dirty, setDirty, load, saveDraft, publish, discard, restore } =
    useDocument<AnnBody>('announcements');
  const [items, setItems] = useState<Announcement[] | null>(null);
  const [editing, setEditing] = useState<Announcement | null>(null);
  const [now] = useState(() => Date.now());
  const { confirm } = useUi();
  const current = items ?? (doc?.draft ?? doc?.published)?.body.items ?? [];

  if (error) return <Notice tone="bad">{error}</Notice>;
  if (!doc) return <div className={s.skeleton} />;
  // "Live" and "Scheduled" only for what's actually published, exactly as it is here.
  const published = new Set(
    (doc.published?.body.items ?? []).map((a) =>
      JSON.stringify([a.id, a.message, a.link, a.startsAt, a.endsAt]),
    ),
  );
  const stateOf = (a: Announcement) =>
    Date.parse(a.endsAt) <= now
      ? ['Ended', s.quiet]
      : !published.has(JSON.stringify([a.id, a.message, a.link, a.startsAt, a.endsAt]))
        ? ['Not published', s.wait]
        : Date.parse(a.startsAt) <= now
          ? ['Live', s.ok]
          : ['Scheduled', s.wait];

  const put = (next: Announcement[]) => {
    setItems(next);
    setDirty(true);
  };
  return (
    <>
      <div className={s.row} style={{ marginBottom: 12 }}>
        <Button
          variant="primary"
          icon="plus"
          onClick={() => {
            const start = new Date();
            start.setHours(0, 0, 0, 0);
            const end = new Date(start);
            end.setDate(end.getDate() + 14);
            setEditing({
              id: crypto.randomUUID(),
              message: '',
              link: 'quote',
              startsAt: start.toISOString(),
              endsAt: end.toISOString(),
            });
          }}
        >
          New announcement
        </Button>
      </div>
      {current.length === 0 ? (
        <div className={s.empty}>
          <Icon name="megaphone" size={40} />
          <h3>No announcements</h3>
          <p className={cx(s.small, s.muted)}>
            Add one for holidays, new dates or a special offer. It starts and stops on its own.
          </p>
        </div>
      ) : (
        <ul className={cx(s.list, s.card)}>
          {current.map((a) => {
            const [label, cls] = stateOf(a);
            return (
              <li key={a.id} className={s.item}>
                <span className={s.grow} style={{ minWidth: 200 }}>
                  <b className={s.ink}>{a.message}</b>
                  <div className={cx(s.tiny, s.muted)}>
                    {when(a.startsAt, false)} to {when(new Date(Date.parse(a.endsAt) - 1), false)} ·
                    links to {LINK_LABELS[a.link]}
                  </div>
                </span>
                <span className={cx(s.chip, cls)}>{label}</span>
                <Button small onClick={() => setEditing(a)}>
                  Edit
                </Button>
                <Button
                  small
                  variant="danger"
                  onClick={async () => {
                    if (
                      await confirm({
                        title: 'Remove this announcement?',
                        body: 'It disappears from the website when you publish.',
                        confirm: 'Remove',
                        danger: true,
                      })
                    )
                      put(current.filter((x) => x.id !== a.id));
                  }}
                >
                  Remove
                </Button>
              </li>
            );
          })}
        </ul>
      )}
      <p className={cx(s.small, s.muted)} style={{ marginTop: 12 }}>
        Only the first live announcement shows at a time. Changes go live when you publish.
      </p>
      {editing && (
        <AnnouncementSheet
          value={editing}
          onClose={() => setEditing(null)}
          onSave={(a) => {
            put(
              current.some((x) => x.id === a.id)
                ? current.map((x) => (x.id === a.id ? a : x))
                : [...current, a],
            );
            setEditing(null);
          }}
        />
      )}
      <PublishBar
        docKey="announcements"
        idleLabel="No announcements"
        doc={doc}
        dirty={dirty}
        conflict={conflict}
        previewPage="/"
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

function AnnouncementSheet({
  value,
  onClose,
  onSave,
}: {
  value: Announcement;
  onClose: () => void;
  onSave: (a: Announcement) => void;
}) {
  const [message, setMessage] = useState(value.message);
  const [link, setLink] = useState(value.link);
  const [start, setStart] = useState(dateInput(value.startsAt));
  const [end, setEnd] = useState(dateInput(new Date(Date.parse(value.endsAt) - 1).toISOString()));
  const startsAt = new Date(`${start}T00:00`);
  const endsAt = new Date(`${end}T00:00`);
  endsAt.setDate(endsAt.getDate() + 1); // shows through the whole last day
  const problem = !message.trim()
    ? 'Write the message.'
    : !start || !end || endsAt <= startsAt
      ? 'The last day must be on or after the first day.'
      : null;
  return (
    <Sheet
      title="Announcement"
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button
            variant="primary"
            disabled={!!problem}
            onClick={() =>
              onSave({
                ...value,
                message: message.trim(),
                link,
                startsAt: startsAt.toISOString(),
                endsAt: endsAt.toISOString(),
              })
            }
          >
            Done
          </Button>
        </>
      }
    >
      <Field label="Message" count={{ value: message.length, max: 120 }}>
        {(p) => (
          <input
            {...p}
            className={s.input}
            maxLength={120}
            value={message}
            onChange={(e) => setMessage(e.target.value)}
          />
        )}
      </Field>
      <Field label="Button links to" hint="Links stay inside your website.">
        {(p) => (
          <select
            {...p}
            className={s.input}
            value={link}
            onChange={(e) => setLink(e.target.value as Announcement['link'])}
          >
            {Object.entries(LINK_LABELS).map(([k, l]) => (
              <option key={k} value={k}>
                {l}
              </option>
            ))}
          </select>
        )}
      </Field>
      <div className={cx(s.grid, s.g2)} style={{ marginTop: 14 }}>
        <Field label="First day">
          {(p) => (
            <input
              {...p}
              className={s.input}
              type="date"
              value={start}
              onChange={(e) => setStart(e.target.value)}
            />
          )}
        </Field>
        <Field label="Last day" hint="Required, so nothing stays up by accident.">
          {(p) => (
            <input
              {...p}
              className={s.input}
              type="date"
              value={end}
              onChange={(e) => setEnd(e.target.value)}
            />
          )}
        </Field>
      </div>
      {problem && message && (
        <p className={s.err} style={{ marginTop: 8 }}>
          {problem}
        </p>
      )}
      <div className={s.field} style={{ marginTop: 14 }}>
        <span className={s.label}>Preview</span>
        <div className={s.annPreview}>
          <span>✦</span> {message || 'Your message'}{' '}
          {link !== 'none' && <u>{link === 'quote' ? 'Get in Touch' : 'See services'}</u>}
        </div>
      </div>
    </Sheet>
  );
}

// ------------------------------------------------------------------ changes & versions
type Summary = {
  key: string;
  label: string;
  publishedVersion: number | null;
  publishedAt: string | null;
  publishedBy: string | null;
  hasDraft: boolean;
  draftSavedAt: string | null;
  draftSavedBy: string | null;
};
const EDITORS: Record<string, string> = {
  home: '/admin/website',
  about: '/admin/website',
  seo: '/admin/website',
  services: '/admin/services',
  gallery: '/admin/gallery',
  testimonials: '/admin/reviews',
  business: '/admin/business',
  announcements: '/admin/business',
};

export function ChangesPage() {
  return (
    <AdminShell title="Changes & versions">
      <ChangesContent />
    </AdminShell>
  );
}

function ChangesContent() {
  const { can } = useSession();
  const { toast, confirm } = useUi();
  const [items, setItems] = useState<Summary[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const load = () =>
    api<Summary[]>('/content')
      .then(setItems)
      .catch((e) => setError(errorText(e)));
  useEffect(() => {
    load();
  }, []);

  const drafts = items?.filter((i) => i.hasDraft) ?? [];
  const publishAll = async () => {
    if (
      !(await confirm({
        title: `Publish ${drafts.length} ${drafts.length === 1 ? 'change' : 'changes'}?`,
        body: 'Visitors will see them. Current versions are kept, so you can restore them.',
        confirm: 'Publish all',
      }))
    )
      return;
    setBusy(true);
    const messages: string[] = [];
    try {
      for (const d of drafts) {
        const view = await api<{ draft: { token: string } | null }>(`/content/${d.key}`);
        if (!view.draft) continue;
        messages.push(
          (
            await api<{ message: string }>(`/content/${d.key}/publish`, {
              method: 'POST',
              body: { token: view.draft.token },
            })
          ).message,
        );
      }
      toast(
        messages.some((m) => m.includes('within'))
          ? messages.find((m) => m.includes('within'))!
          : 'Published. Your website now shows these changes.',
        'globe',
      );
    } catch (e) {
      toast(errorText(e), 'alert', true);
    } finally {
      setBusy(false);
      load();
    }
  };

  return (
    <>
      <PageHead
        title="Changes & versions"
        sub="Edit, save a draft, preview, then publish. Every published version is kept."
      />
      {error && <Notice tone="bad">{error}</Notice>}
      {!items && !error && <div className={s.skeleton} />}
      {items && (
        <div className={cx(s.grid, s.gMain)}>
          <section className={cx(s.card, s.pad)} aria-labelledby="w-h">
            <div className={s.cardHead}>
              <h2 id="w-h">Waiting to publish</h2>
              <span className={cx(s.badge, drafts.length === 0 && s.badgeQuiet)}>
                {drafts.length}
              </span>
            </div>
            {drafts.length === 0 ? (
              <p className={cx(s.small, s.muted)}>
                Everything is live. Your website matches your latest changes.
              </p>
            ) : (
              <>
                <ul className={s.list}>
                  {drafts.map((d) => (
                    <li key={d.key} className={s.item} style={{ padding: '12px 0' }}>
                      <span className={cx(s.chip, s.warnChip)}>Draft</span>
                      <span className={s.grow}>
                        <b className={s.ink}>{d.label}</b>
                        <div className={cx(s.tiny, s.muted)}>
                          Saved {d.draftSavedAt ? when(d.draftSavedAt).toLowerCase() : ''}
                          {d.draftSavedBy ? ` by ${d.draftSavedBy}` : ''}
                        </div>
                      </span>
                      <Link className={cx(s.btn, s.sm)} href={EDITORS[d.key] ?? '/admin'}>
                        Open
                      </Link>
                    </li>
                  ))}
                </ul>
                {can('Content.Publish') && (
                  <Button
                    variant="primary"
                    style={{ marginTop: 14 }}
                    busy={busy}
                    onClick={publishAll}
                  >
                    Publish all {drafts.length}
                  </Button>
                )}
              </>
            )}
          </section>
          <section className={cx(s.card, s.pad)} aria-labelledby="l-h">
            <div className={s.cardHead}>
              <h2 id="l-h">On your website now</h2>
            </div>
            <ul className={s.list}>
              {items.map((d) => (
                <li key={d.key} className={s.item} style={{ padding: '10px 0' }}>
                  <span className={s.grow}>
                    <b className={s.ink}>{d.label}</b>
                    <div className={cx(s.tiny, s.muted)}>
                      {d.publishedVersion
                        ? `Version ${d.publishedVersion} · published ${when(d.publishedAt!).toLowerCase()}${d.publishedBy ? ` by ${d.publishedBy}` : ''}`
                        : 'Original wording (nothing published yet)'}
                    </div>
                  </span>
                </li>
              ))}
            </ul>
            <p className={cx(s.tiny, s.muted)} style={{ marginTop: 10 }}>
              To bring back an earlier version, open that area and choose Versions.
            </p>
          </section>
        </div>
      )}
    </>
  );
}
