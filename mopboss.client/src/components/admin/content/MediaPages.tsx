'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import editable from '@/content/editable.json';
import { api, errorText } from '../api';
import { AdminShell } from '../AdminShell';
import { Icon } from '../icons';
import { Button, Field, Notice, PageHead, Sheet, Toggle, cx, s, useUi, when } from '../ui';
import { PublishBar } from './PublishBar';
import { confirmLeave, useDocument } from './useDocument';

export type Photo = {
  id: string;
  src: string;
  fileName: string;
  width: number;
  height: number;
  bytes: number;
  widths: number[];
  altText: string;
  permissionConfirmed: boolean;
  uploadedAt: string;
  archived: boolean;
  onWebsite: boolean;
  inDraft: boolean;
  token: string;
};

const ACCEPT =
  'image/jpeg,image/png,image/webp,image/heic,image/heif,.heic,.heif,.jpg,.jpeg,.png,.webp';
const thumb = (p: Pick<Photo, 'src' | 'widths'>) => `${p.src}/${p.widths[0]}.webp`;
const ready = (p: Photo) => !!p.altText.trim() && p.permissionConfirmed;

function usePhotos(archived = false) {
  const [photos, setPhotos] = useState<Photo[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const load = useCallback(() => {
    api<Photo[]>(`/media${archived ? '?archived=true' : ''}`)
      .then((p) => {
        setPhotos(p);
        setError(null);
      })
      .catch((e) => setError(errorText(e)));
  }, [archived]);
  useEffect(() => {
    load();
  }, [load]);
  return { photos, setPhotos, error, load };
}

function PhotoStatus({ p }: { p: Photo }) {
  if (p.archived) return <span className={cx(s.chip, s.quiet)}>Archived</span>;
  if (!p.altText.trim()) return <span className={cx(s.chip, s.wait)}>Needs a description</span>;
  if (!p.permissionConfirmed) return <span className={cx(s.chip, s.wait)}>Needs permission</span>;
  if (p.onWebsite) return <span className={cx(s.chip, s.ok)}>On your website</span>;
  return <span className={cx(s.chip, s.quiet)}>Ready</span>;
}

// ------------------------------------------------------------------ photo library
export function PhotosPage() {
  const [tab, setTab] = useState<'current' | 'archived'>('current');
  return (
    <AdminShell title="Photos">
      <PageHead
        title="Photos"
        sub="Upload photos from your phone or computer. They stay private until you use them in Before & after and publish."
      >
        <div className={s.pills} role="tablist" aria-label="Which photos">
          {(
            [
              ['current', 'Photos'],
              ['archived', 'Archived'],
            ] as const
          ).map(([k, l]) => (
            <button
              key={k}
              type="button"
              role="tab"
              aria-selected={tab === k}
              onClick={() => setTab(k)}
            >
              {l}
            </button>
          ))}
        </div>
      </PageHead>
      <Library key={tab} archived={tab === 'archived'} />
    </AdminShell>
  );
}

function Library({ archived }: { archived: boolean }) {
  const { photos, setPhotos, error, load } = usePhotos(archived);
  const [open, setOpen] = useState<Photo | null>(null);
  const [queue, setQueue] = useState<
    Array<{ name: string; state: 'waiting' | 'working' | string }>
  >([]);
  const input = useRef<HTMLInputElement>(null);
  const { toast } = useUi();

  const upload = async (files: FileList) => {
    const list = Array.from(files).slice(0, 20);
    setQueue(list.map((f) => ({ name: f.name, state: 'waiting' })));
    let added = 0;
    // One at a time: the server processes one photo at a time anyway, and phones on mobile
    // data do better with one upload in flight.
    for (let i = 0; i < list.length; i++) {
      setQueue((q) => q.map((x, j) => (j === i ? { ...x, state: 'working' } : x)));
      const form = new FormData();
      form.append('file', list[i]);
      try {
        const photo = await api<Photo>('/media', { method: 'POST', form });
        setPhotos((p) => [photo, ...(p ?? [])]);
        added++;
        setQueue((q) => q.map((x, j) => (j === i ? { ...x, state: 'done' } : x)));
      } catch (e) {
        const message = errorText(e);
        setQueue((q) => q.map((x, j) => (j === i ? { ...x, state: message } : x)));
      }
    }
    setQueue((q) => q.filter((x) => x.state !== 'done')); // failures stay listed with the reason
    if (added) toast(added === 1 ? 'Photo added.' : `${added} photos added.`, 'image');
  };

  if (error) return <Notice tone="bad">{error}</Notice>;
  if (!photos) return <div className={s.skeleton} />;

  return (
    <>
      {!archived && (
        <div className={s.row} style={{ marginBottom: 12 }}>
          <Button variant="primary" icon="upload" onClick={() => input.current?.click()}>
            Upload photos
          </Button>
          <input
            ref={input}
            type="file"
            accept={ACCEPT}
            multiple
            hidden
            onChange={(e) => {
              if (e.target.files?.length) upload(e.target.files);
              e.target.value = '';
            }}
          />
          <span className={cx(s.tiny, s.muted)}>
            JPEG, PNG, WebP or iPhone photos, up to 25 MB each. Location and camera details are
            removed.
          </span>
        </div>
      )}
      {queue.length > 0 && (
        <ul className={cx(s.list, s.card)} style={{ marginBottom: 12 }} aria-live="polite">
          {queue.map((q, i) => (
            <li key={`${q.name}-${i}`} className={s.item}>
              <span className={s.grow}>{q.name}</span>
              {q.state === 'waiting' ? (
                <span className={cx(s.chip, s.quiet)}>Waiting</span>
              ) : q.state === 'done' ? (
                <span className={cx(s.chip, s.ok)}>Added</span>
              ) : q.state === 'working' ? (
                <span className={cx(s.chip, s.wait)}>Uploading…</span>
              ) : (
                <span className={cx(s.small)} style={{ color: 'var(--bad)' }}>
                  {q.state}
                </span>
              )}
            </li>
          ))}
          {queue.every((q) => !['waiting', 'working', 'done'].includes(q.state)) && (
            <li className={s.item}>
              <Button small onClick={() => setQueue([])}>
                Clear
              </Button>
            </li>
          )}
        </ul>
      )}
      {photos.length === 0 ? (
        <div className={s.empty}>
          <Icon name="image" size={40} />
          <h3>{archived ? 'Nothing archived' : 'No photos yet'}</h3>
          <p className={cx(s.small, s.muted)}>
            {archived
              ? 'Archived photos appear here. You can bring them back any time.'
              : 'Upload before and after photos from your jobs to build your gallery.'}
          </p>
        </div>
      ) : (
        <ul className={s.photoGrid}>
          {photos.map((p) => (
            <li key={p.id}>
              <button type="button" className={s.photoTile} onClick={() => setOpen(p)}>
                {/* eslint-disable-next-line @next/next/no-img-element -- private, already resized */}
                <img src={thumb(p)} alt={p.altText || p.fileName} loading="lazy" />
                <span className={s.photoMeta}>
                  <PhotoStatus p={p} />
                </span>
              </button>
            </li>
          ))}
        </ul>
      )}
      {open && (
        <PhotoSheet
          photo={open}
          onClose={() => setOpen(null)}
          onChanged={(next) => {
            setPhotos((list) =>
              (list ?? [])
                .map((x) => (x.id === next.id ? next : x))
                .filter((x) => x.archived === archived),
            );
            setOpen(next.archived === archived ? next : null);
          }}
          onConflict={() => {
            setOpen(null);
            load();
          }}
        />
      )}
    </>
  );
}

function PhotoSheet({
  photo,
  onClose,
  onChanged,
  onConflict,
}: {
  photo: Photo;
  onClose: () => void;
  onChanged: (p: Photo) => void;
  onConflict: () => void;
}) {
  const [alt, setAlt] = useState(photo.altText);
  const [permission, setPermission] = useState(photo.permissionConfirmed);
  const [busy, setBusy] = useState(false);
  const [replacing, setReplacing] = useState(false);
  const { toast, confirm } = useUi();
  const replaceInput = useRef<HTMLInputElement>(null);
  const [replacePermission, setReplacePermission] = useState(false);
  const changed = alt.trim() !== photo.altText || permission !== photo.permissionConfirmed;

  const run = async (fn: () => Promise<void>) => {
    setBusy(true);
    try {
      await fn();
    } catch (e) {
      toast(errorText(e), 'alert', true);
      if ((e as { status?: number }).status === 409) onConflict();
    } finally {
      setBusy(false);
    }
  };

  return (
    <Sheet
      wide
      title={photo.fileName}
      onClose={onClose}
      footer={
        photo.archived ? (
          <>
            <Button onClick={onClose}>Close</Button>
            <Button
              variant="primary"
              busy={busy}
              onClick={() =>
                run(async () => {
                  const next = await api<Photo>(`/media/${photo.id}/restore`, {
                    method: 'POST',
                    body: { token: photo.token },
                  });
                  toast('Photo brought back.');
                  onChanged(next);
                })
              }
            >
              Bring back
            </Button>
          </>
        ) : (
          <>
            <Button onClick={onClose}>Close</Button>
            <Button
              variant="primary"
              busy={busy}
              disabled={!changed}
              onClick={() =>
                run(async () => {
                  const next = await api<Photo>(`/media/${photo.id}`, {
                    method: 'PATCH',
                    body: { altText: alt, permissionConfirmed: permission, token: photo.token },
                  });
                  toast('Saved.');
                  onChanged(next);
                })
              }
            >
              Save
            </Button>
          </>
        )
      }
    >
      {/* eslint-disable-next-line @next/next/no-img-element -- private preview */}
      <img
        src={`${photo.src}/${photo.widths[Math.min(1, photo.widths.length - 1)]}.webp`}
        alt={photo.altText || photo.fileName}
        className={s.photoPreview}
      />
      <p className={cx(s.tiny, s.muted)} style={{ margin: '8px 0 14px' }}>
        {photo.width} × {photo.height} · uploaded {when(photo.uploadedAt).toLowerCase()}
        {photo.onWebsite ? ' · on your website' : photo.inDraft ? ' · in a gallery draft' : ''}
      </p>
      {!photo.archived && (
        <>
          <Field
            label="Describe the photo"
            hint="For people who can't see it, for example: Kitchen counters after a deep clean."
            count={{ value: alt.length, max: 200 }}
          >
            {(p) => (
              <input
                {...p}
                className={s.input}
                maxLength={200}
                value={alt}
                onChange={(e) => setAlt(e.target.value)}
              />
            )}
          </Field>
          <Toggle
            label="I have the customer's permission to show this photo"
            checked={permission}
            onChange={setPermission}
          />
          <p className={cx(s.tiny, s.muted)} style={{ margin: '6px 0 16px' }}>
            Needed before it can go on your website. Check that nothing personal (names, mail,
            family photos, house numbers) is visible.
          </p>
          <div className={cx(s.row, s.wrap)} style={{ gap: 8 }}>
            <Button small icon="refresh" onClick={() => setReplacing((r) => !r)}>
              Replace photo
            </Button>
            <Button
              small
              variant="danger"
              icon="archive"
              disabled={busy}
              onClick={() =>
                run(async () => {
                  if (photo.onWebsite || photo.inDraft) {
                    toast(
                      'This photo is used in Before & after. Remove it there first (and publish).',
                      'alert',
                      true,
                    );
                    return;
                  }
                  const ok = await confirm({
                    title: 'Archive this photo?',
                    body: 'It leaves your library. You can bring it back from Archived.',
                    confirm: 'Archive',
                    danger: true,
                  });
                  if (!ok) return;
                  const next = await api<Photo>(`/media/${photo.id}/archive`, {
                    method: 'POST',
                    body: { token: photo.token },
                  });
                  toast('Photo archived.');
                  onChanged(next);
                })
              }
            >
              Archive
            </Button>
          </div>
          {replacing && (
            <div className={cx(s.card, s.pad)} style={{ marginTop: 12 }}>
              <p className={s.small}>
                The new photo takes this one&apos;s place everywhere it&apos;s used
                {photo.onWebsite ? ', including your website' : ''}.
              </p>
              <Toggle
                label="I have the customer's permission to show the new photo"
                checked={replacePermission}
                onChange={setReplacePermission}
              />
              <div style={{ marginTop: 10 }}>
                <Button
                  small
                  variant="primary"
                  icon="upload"
                  busy={busy}
                  disabled={photo.onWebsite && !replacePermission}
                  onClick={() => replaceInput.current?.click()}
                >
                  Choose the new photo
                </Button>
                <input
                  ref={replaceInput}
                  type="file"
                  accept={ACCEPT}
                  hidden
                  onChange={(e) => {
                    const file = e.target.files?.[0];
                    e.target.value = '';
                    if (!file) return;
                    run(async () => {
                      const form = new FormData();
                      form.append('file', file);
                      form.append('token', photo.token);
                      form.append('permissionConfirmed', String(replacePermission));
                      const next = await api<Photo>(`/media/${photo.id}/replace`, {
                        method: 'POST',
                        form,
                      });
                      toast('Photo replaced.', 'image');
                      setReplacing(false);
                      onChanged(next);
                    });
                  }}
                />
              </div>
            </div>
          )}
        </>
      )}
    </Sheet>
  );
}

// ------------------------------------------------------------------ before & after gallery
type Pair = { id: string; category: string; before: string; after: string; caption: string };

export function GalleryEditorPage() {
  return (
    <AdminShell title="Before & after">
      <PageHead
        title="Before & after"
        sub="Pick a before and an after photo for each job. Only published pairs appear on your website."
      />
      <GalleryEditor />
    </AdminShell>
  );
}

function GalleryEditor() {
  const { doc, error, conflict, dirty, setDirty, load, saveDraft, publish, discard, restore } =
    useDocument<{ items: Pair[] }>('gallery');
  const { photos } = usePhotos();
  const [items, setItems] = useState<Pair[] | null>(null);
  const [editing, setEditing] = useState<Pair | null>(null);
  const { confirm } = useUi();

  if (error) return <Notice tone="bad">{error}</Notice>;
  if (!doc || !photos) return <div className={s.skeleton} />;
  const current = items ?? (doc.draft ?? doc.published)?.body.items ?? [];
  const byId = new Map(photos.map((p) => [p.id, p]));
  const notReady = current
    .flatMap((x) => [byId.get(x.before), byId.get(x.after)])
    .filter((p): p is Photo => !!p && !ready(p));

  const put = (next: Pair[]) => {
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
          disabled={current.length >= 40 || photos.length < 2}
          onClick={() =>
            setEditing({
              id: crypto.randomUUID(),
              category: editable.galleryCategories[0],
              before: '',
              after: '',
              caption: '',
            })
          }
        >
          New pair
        </Button>
        {photos.length < 2 && (
          <span className={cx(s.small, s.muted)}>Upload at least two photos in Photos first.</span>
        )}
      </div>
      {notReady.length > 0 && (
        <div style={{ marginBottom: 12 }}>
          <Notice tone="warn">
            {notReady.length === 1 ? 'One photo needs' : `${notReady.length} photos need`} a
            description and your customer&apos;s permission before you can publish. Open them in
            Photos.
          </Notice>
        </div>
      )}
      {current.length === 0 ? (
        <div className={s.empty}>
          <Icon name="image" size={40} />
          <h3>No photo pairs yet</h3>
          <p className={cx(s.small, s.muted)}>
            Until you publish some, the gallery shows only the illustrated demo.
          </p>
        </div>
      ) : (
        <ul className={cx(s.list, s.card)}>
          {current.map((x, i) => {
            const b = byId.get(x.before);
            const a = byId.get(x.after);
            return (
              <li key={x.id} className={s.item}>
                <span className={s.pairThumbs} aria-hidden="true">
                  {/* eslint-disable @next/next/no-img-element -- private thumbnails */}
                  {b ? <img src={thumb(b)} alt="" /> : <span />}
                  {a ? <img src={thumb(a)} alt="" /> : <span />}
                  {/* eslint-enable @next/next/no-img-element */}
                </span>
                <span className={s.grow} style={{ minWidth: 140 }}>
                  <b className={s.ink}>{x.category}</b>
                  <div className={cx(s.tiny, s.muted)}>{x.caption || 'No caption'}</div>
                </span>
                <span className={s.row} style={{ gap: 4 }}>
                  <button
                    type="button"
                    className={cx(s.iconBtn, s.iconBtnSm)}
                    aria-label="Move up"
                    disabled={i === 0}
                    onClick={() => move(i, -1)}
                  >
                    <Icon name="up" />
                  </button>
                  <button
                    type="button"
                    className={cx(s.iconBtn, s.iconBtnSm)}
                    aria-label="Move down"
                    disabled={i === current.length - 1}
                    onClick={() => move(i, 1)}
                  >
                    <Icon name="down" />
                  </button>
                </span>
                <Button small onClick={() => setEditing(x)}>
                  Edit
                </Button>
                <Button
                  small
                  variant="danger"
                  onClick={async () => {
                    if (
                      await confirm({
                        title: 'Remove this pair?',
                        body: 'It leaves your website when you publish. The photos stay in your library.',
                        confirm: 'Remove',
                        danger: true,
                      })
                    )
                      put(current.filter((y) => y.id !== x.id));
                  }}
                >
                  Remove
                </Button>
              </li>
            );
          })}
        </ul>
      )}
      {editing && (
        <PairSheet
          value={editing}
          photos={photos}
          onClose={() => setEditing(null)}
          onSave={(x) => {
            put(
              current.some((y) => y.id === x.id)
                ? current.map((y) => (y.id === x.id ? x : y))
                : [...current, x],
            );
            setEditing(null);
          }}
        />
      )}
      <PublishBar
        docKey="gallery"
        idleLabel="Demo only"
        doc={doc}
        dirty={dirty}
        conflict={conflict}
        previewPage="/gallery"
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

function PhotoPicker({
  label,
  photos,
  value,
  exclude,
  onChange,
}: {
  label: string;
  photos: Photo[];
  value: string;
  exclude: string;
  onChange: (id: string) => void;
}) {
  return (
    <fieldset className={s.fieldset} style={{ marginBottom: 14 }}>
      <legend className={s.label} style={{ marginBottom: 6 }}>
        {label}
      </legend>
      <div className={s.pickGrid} role="radiogroup" aria-label={label}>
        {photos
          .filter((p) => p.id !== exclude)
          .map((p) => (
            <label key={p.id} className={s.pick}>
              <input
                type="radio"
                name={label}
                checked={value === p.id}
                onChange={() => onChange(p.id)}
              />
              {/* eslint-disable-next-line @next/next/no-img-element -- private thumbnail */}
              <img src={thumb(p)} alt={p.altText || p.fileName} loading="lazy" />
              {!ready(p) && <span className={s.pickFlag}>Needs details</span>}
            </label>
          ))}
      </div>
    </fieldset>
  );
}

function PairSheet({
  value,
  photos,
  onClose,
  onSave,
}: {
  value: Pair;
  photos: Photo[];
  onClose: () => void;
  onSave: (x: Pair) => void;
}) {
  const [x, setX] = useState(value);
  const problem = !x.before
    ? 'Choose the before photo.'
    : !x.after
      ? 'Choose the after photo.'
      : null;
  return (
    <Sheet
      wide
      title="Photo pair"
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button
            variant="primary"
            disabled={!!problem}
            onClick={() => onSave({ ...x, caption: x.caption.trim() })}
          >
            Done
          </Button>
        </>
      }
    >
      <div className={s.grid} style={{ gridTemplateColumns: '1fr 1fr', gap: 12 }}>
        <Field label="Room">
          {(p) => (
            <select
              {...p}
              className={s.input}
              value={x.category}
              onChange={(e) => setX({ ...x, category: e.target.value })}
            >
              {editable.galleryCategories.map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field label="Caption" hint="Optional" count={{ value: x.caption.length, max: 80 }}>
          {(p) => (
            <input
              {...p}
              className={s.input}
              maxLength={80}
              placeholder="Deep clean · May 2026"
              value={x.caption}
              onChange={(e) => setX({ ...x, caption: e.target.value })}
            />
          )}
        </Field>
      </div>
      <PhotoPicker
        label="Before"
        photos={photos}
        value={x.before}
        exclude={x.after}
        onChange={(id) => setX({ ...x, before: id })}
      />
      <PhotoPicker
        label="After"
        photos={photos}
        value={x.after}
        exclude={x.before}
        onChange={(id) => setX({ ...x, after: id })}
      />
      {problem && (
        <p className={cx(s.tiny, s.muted)} role="status">
          {problem}
        </p>
      )}
    </Sheet>
  );
}

// ------------------------------------------------------------------ reviews
type ReviewItem = {
  id: string;
  quote: string;
  firstName: string;
  neighborhood: string;
  date: string;
  permission: boolean;
};

export function ReviewsPage() {
  return (
    <AdminShell title="Reviews">
      <PageHead
        title="Reviews"
        sub="Your customers' words, exactly as they agreed to share them. First names only."
      />
      <ReviewsEditor />
    </AdminShell>
  );
}

function ReviewsEditor() {
  const { doc, error, conflict, dirty, setDirty, load, saveDraft, publish, discard, restore } =
    useDocument<{ items: ReviewItem[] }>('testimonials');
  const [items, setItems] = useState<ReviewItem[] | null>(null);
  const [editing, setEditing] = useState<ReviewItem | null>(null);
  const { confirm } = useUi();

  if (error) return <Notice tone="bad">{error}</Notice>;
  if (!doc) return <div className={s.skeleton} />;
  const current = items ?? (doc.draft ?? doc.published)?.body.items ?? [];
  const put = (next: ReviewItem[]) => {
    setItems(next);
    setDirty(true);
  };

  return (
    <>
      <div className={s.row} style={{ marginBottom: 12 }}>
        <Button
          variant="primary"
          icon="plus"
          disabled={current.length >= 30}
          onClick={() =>
            setEditing({
              id: crypto.randomUUID(),
              quote: '',
              firstName: '',
              neighborhood: '',
              date: '',
              permission: false,
            })
          }
        >
          New review
        </Button>
      </div>
      {current.length === 0 ? (
        <div className={s.empty}>
          <Icon name="star" size={40} />
          <h3>No reviews yet</h3>
          <p className={cx(s.small, s.muted)}>
            Add a review once a customer has said you can share it.
          </p>
        </div>
      ) : (
        <ul className={cx(s.list, s.card)}>
          {current.map((r) => (
            <li key={r.id} className={s.item}>
              <span className={s.grow} style={{ minWidth: 180 }}>
                <b className={s.ink}>&ldquo;{r.quote}&rdquo;</b>
                <div className={cx(s.tiny, s.muted)}>
                  {r.firstName}
                  {r.neighborhood ? `, ${r.neighborhood}` : ''}
                  {r.date ? ` · ${r.date}` : ''}
                </div>
              </span>
              <span className={cx(s.chip, r.permission ? s.ok : s.wait)}>
                {r.permission ? 'Permission given' : 'Needs permission'}
              </span>
              <Button small onClick={() => setEditing(r)}>
                Edit
              </Button>
              <Button
                small
                variant="danger"
                onClick={async () => {
                  if (
                    await confirm({
                      title: 'Remove this review?',
                      body: 'It leaves your website when you publish.',
                      confirm: 'Remove',
                      danger: true,
                    })
                  )
                    put(current.filter((y) => y.id !== r.id));
                }}
              >
                Remove
              </Button>
            </li>
          ))}
        </ul>
      )}
      {editing && (
        <ReviewSheet
          value={editing}
          onClose={() => setEditing(null)}
          onSave={(r) => {
            put(
              current.some((y) => y.id === r.id)
                ? current.map((y) => (y.id === r.id ? r : y))
                : [...current, r],
            );
            setEditing(null);
          }}
        />
      )}
      <PublishBar
        docKey="testimonials"
        idleLabel="No reviews"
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

function ReviewSheet({
  value,
  onClose,
  onSave,
}: {
  value: ReviewItem;
  onClose: () => void;
  onSave: (r: ReviewItem) => void;
}) {
  const [r, setR] = useState(value);
  const problem = !r.quote.trim()
    ? "Add the customer's words."
    : !r.firstName.trim()
      ? "Add the customer's first name."
      : null;
  const text = (
    k: 'firstName' | 'neighborhood' | 'date',
    label: string,
    max: number,
    hint?: string,
  ) => (
    <Field label={label} hint={hint} count={{ value: r[k].length, max }}>
      {(p) => (
        <input
          {...p}
          className={s.input}
          maxLength={max}
          value={r[k]}
          onChange={(e) => setR({ ...r, [k]: e.target.value })}
        />
      )}
    </Field>
  );
  return (
    <Sheet
      title="Review"
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button
            variant="primary"
            disabled={!!problem}
            onClick={() =>
              onSave({
                ...r,
                quote: r.quote.trim(),
                firstName: r.firstName.trim(),
                neighborhood: r.neighborhood.trim(),
                date: r.date.trim(),
              })
            }
          >
            Done
          </Button>
        </>
      }
    >
      <Field
        label="What they said"
        hint="Exactly as they agreed to share it."
        count={{ value: r.quote.length, max: 400 }}
      >
        {(p) => (
          <textarea
            {...p}
            className={s.input}
            maxLength={400}
            rows={4}
            value={r.quote}
            onChange={(e) => setR({ ...r, quote: e.target.value })}
          />
        )}
      </Field>
      {text('firstName', 'First name', 40, 'First name only, as they agreed.')}
      {text('neighborhood', 'Area', 60, 'Optional, for example: Hyde Park.')}
      {text('date', 'When', 30, 'Optional, for example: March 2026.')}
      <Toggle
        label="The customer said I can share this on my website"
        checked={r.permission}
        onChange={(v) => setR({ ...r, permission: v })}
      />
      <p className={cx(s.tiny, s.muted)} style={{ marginTop: 6 }}>
        Reviews without permission can be saved, but won&apos;t publish.
      </p>
      {problem && (
        <p className={cx(s.tiny, s.muted)} role="status" style={{ marginTop: 8 }}>
          {problem}
        </p>
      )}
    </Sheet>
  );
}
