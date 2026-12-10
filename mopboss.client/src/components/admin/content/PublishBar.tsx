'use client';

import { useEffect, useState } from 'react';
import { api, errorText } from '../api';
import { Icon } from '../icons';
import { useSession } from '../session';
import { Button, Notice, Sheet, cx, s, useUi, when } from '../ui';
import type { DocumentView, PublishResult } from './useDocument';

type History = {
  version: number;
  state: string;
  createdAt: string;
  publishedAt: string | null;
  publishedBy: string | null;
};

/**
 * The editor's publishing bar: where things stand (unsaved / draft / live), save draft, preview
 * the real page, publish (with an honest result), versions and discard.
 */
export function PublishBar<B>({
  docKey,
  doc,
  dirty,
  conflict,
  previewPage,
  idleLabel = 'Original wording',
  onSave,
  onPublish,
  onDiscard,
  onRestore,
  onReload,
}: {
  docKey: string;
  doc: DocumentView<B>;
  dirty: boolean;
  conflict: boolean;
  previewPage?: string;
  /** What the bar says before anything has been published. */
  idleLabel?: string;
  onSave: () => Promise<DocumentView<B> | null>;
  onPublish: (token: string) => Promise<PublishResult | null>;
  onDiscard: () => Promise<unknown>;
  onRestore: (version: number) => Promise<unknown>;
  onReload: () => void;
}) {
  const { toast, confirm } = useUi();
  const { can } = useSession();
  const [busy, setBusy] = useState(false);
  const [versions, setVersions] = useState(false);
  const [more, setMore] = useState(false);
  const [result, setResult] = useState<PublishResult | null>(null);

  const run = async (fn: () => Promise<void>) => {
    setBusy(true);
    try {
      await fn();
    } catch (e) {
      toast(errorText(e), 'alert', true);
    } finally {
      setBusy(false);
    }
  };

  const save = () =>
    run(async () => {
      if (await onSave()) toast("Draft saved. It's not on your website yet.", 'note');
    });

  const preview = () => {
    // Open the tab now (a popup opened after waiting would be blocked), then point it at the page.
    const tab = window.open('about:blank', '_blank');
    run(async () => {
      if (dirty && !(await onSave())) return tab?.close();
      if (tab) tab.location.href = `/hooks/preview?page=${encodeURIComponent(previewPage ?? '/')}`;
    });
  };

  const publish = () =>
    run(async () => {
      let token = doc.draft?.token;
      if (dirty) token = (await onSave())?.draft?.token;
      if (!token) return;
      const ok = await confirm({
        title: 'Publish to your website?',
        body: 'Visitors will see these changes. The current version is kept, so you can restore it any time.',
        confirm: 'Publish now',
        cancel: 'Not yet',
      });
      if (!ok) return;
      const r = await onPublish(token);
      if (r) {
        setResult(r);
        toast(r.message, 'globe');
      }
    });

  const discard = () =>
    run(async () => {
      const ok = await confirm({
        title: 'Discard changes?',
        body: 'Your unpublished changes will be removed. The live website stays as it is.',
        confirm: 'Discard changes',
        cancel: 'Keep them',
        danger: true,
      });
      if (!ok) return;
      await onDiscard();
      toast('Changes discarded.');
    });

  const state = dirty
    ? [
        'dirty',
        <>
          <b>Unsaved changes</b> · only on this screen
        </>,
      ]
    : doc.draft
      ? [
          'draft',
          <>
            <b>Draft saved</b> {when(doc.draft.savedAt).toLowerCase()} · not on the website yet
          </>,
        ]
      : doc.published
        ? [
            'live',
            <>
              <b>Live</b> · published{' '}
              {when(doc.published.publishedAt ?? doc.published.savedAt).toLowerCase()}
            </>,
          ]
        : [
            'live',
            <>
              <b>{idleLabel}</b> · nothing published yet
            </>,
          ];
  const hasChanges = dirty || !!doc.draft;
  const canPublish = can('Content.Publish');

  return (
    <>
      {conflict && (
        <div style={{ marginTop: 14 }}>
          <Notice tone="warn">
            This was changed in another tab or on another device.{' '}
            <button type="button" className={s.linkBtn} onClick={onReload}>
              Reload the latest
            </button>{' '}
            (your unsaved changes here will be lost).
          </Notice>
        </div>
      )}
      {result && !hasChanges && (
        <div style={{ marginTop: 14 }}>
          <Notice tone={result.website === 'updated' ? 'ok' : 'info'} icon="globe">
            {result.message}
          </Notice>
        </div>
      )}
      <div className={s.pubbar} role="region" aria-label="Publishing">
        <span className={s.pubState}>
          <span
            className={cx(
              s.pubDot,
              state[0] === 'dirty' && s.pubDirty,
              state[0] === 'draft' && s.pubDraft,
            )}
          />
          <span>{state[1]}</span>
        </span>
        <Button small className={s.pubOpt} icon="history" onClick={() => setVersions(true)}>
          Versions
        </Button>
        {hasChanges && (
          <Button
            small
            className={s.pubOpt}
            onClick={discard}
            disabled={busy || (!doc.draft && dirty)}
          >
            Discard
          </Button>
        )}
        <Button small className={s.pubOpt} onClick={save} disabled={!dirty} busy={busy}>
          Save draft
        </Button>
        <button
          type="button"
          className={cx(s.iconBtn, s.iconBtnSm, s.pubMore)}
          onClick={() => setMore(true)}
          aria-label="More: save draft, versions, discard"
        >
          <Icon name="more" />
        </button>
        {previewPage && (
          <Button small icon="eye" onClick={preview} disabled={busy}>
            Preview
          </Button>
        )}
        {canPublish && (
          <Button small variant="primary" onClick={publish} disabled={!hasChanges} busy={busy}>
            Publish
          </Button>
        )}
      </div>

      {more && (
        <Sheet title="Draft options" onClose={() => setMore(false)}>
          <div className={s.stack} style={{ ['--gap' as string]: '8px' }}>
            <Button block disabled={!dirty} onClick={() => (setMore(false), save())}>
              Save draft
            </Button>
            <Button block icon="history" onClick={() => (setMore(false), setVersions(true))}>
              Versions
            </Button>
            {hasChanges && (
              <Button block variant="danger" onClick={() => (setMore(false), discard())}>
                Discard changes
              </Button>
            )}
          </div>
        </Sheet>
      )}
      {versions && (
        <VersionsSheet
          docKey={docKey}
          onClose={() => setVersions(false)}
          onRestore={(v) =>
            run(async () => {
              if (dirty && !window.confirm('Restoring replaces your unsaved changes. Continue?'))
                return;
              await onRestore(v);
              setVersions(false);
              toast('Restored as a draft. Preview it, then publish.', 'history');
            })
          }
        />
      )}
    </>
  );
}

function VersionsSheet({
  docKey,
  onClose,
  onRestore,
}: {
  docKey: string;
  onClose: () => void;
  onRestore: (version: number) => void;
}) {
  const [items, setItems] = useState<History[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    api<History[]>(`/content/${docKey}/history`)
      .then(setItems)
      .catch((e) => setError(errorText(e)));
  }, [docKey]);
  return (
    <Sheet title="Published versions" onClose={onClose}>
      {error && <Notice tone="bad">{error}</Notice>}
      {!items && !error && <div className={s.skeleton} />}
      {items?.length === 0 && (
        <p className={s.muted}>
          Nothing has been published yet. The website shows the original wording.
        </p>
      )}
      {items && items.length > 0 && (
        <ol className={s.timeline}>
          {items.map((v) => (
            <li key={v.version} className={v.state === 'Published' ? s.tlStatus : undefined}>
              <div className={s.tlWhen}>
                {when(v.publishedAt ?? v.createdAt)}
                {v.publishedBy ? ` · ${v.publishedBy}` : ''}
                {v.state === 'Published' && <b style={{ color: 'var(--ok)' }}> · Live now</b>}
              </div>
              <div className={s.tlWhat}>Version {v.version}</div>
              {v.state !== 'Published' && (
                <Button small style={{ marginTop: 6 }} onClick={() => onRestore(v.version)}>
                  Restore as draft
                </Button>
              )}
            </li>
          ))}
        </ol>
      )}
      <p className={cx(s.tiny, s.muted)} style={{ marginTop: 12 }}>
        Restoring copies that version into your draft, so you can preview it before it goes live.
      </p>
    </Sheet>
  );
}
