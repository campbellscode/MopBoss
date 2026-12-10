import { draftMode } from 'next/headers';
import styles from './Announcement.module.css';

/** Shown only to an editor previewing unpublished changes (Draft Mode). Never cached for visitors. */
export async function PreviewBanner({ page }: { page: string }) {
  'use cache';
  const { isEnabled } = await draftMode();
  if (!isEnabled) return null;
  return (
    <form
      className={styles.preview}
      method="post"
      action="/hooks/preview/exit"
      role="region"
      aria-label="Preview"
    >
      <span>
        <b>Preview.</b> You&apos;re seeing unpublished changes. Only you can see this.
      </span>
      <input type="hidden" name="page" value={page} />
      <button type="submit">Exit preview</button>
    </form>
  );
}
