import Link from 'next/link';
import { site } from '@/content/site';
import styles from './Announcement.module.css';

const LINKS = {
  quote: ['/contact', 'Get in Touch'],
  services: ['/services', 'See services'],
} as const;

/** Linda's current announcement (if one is running), across the top of every page. */
export async function AnnouncementBar() {
  const { announcement } = await site();
  if (!announcement) return null;
  const link = announcement.link === 'none' ? null : LINKS[announcement.link];
  return (
    <div className={styles.bar} role="region" aria-label="Announcement">
      <span className={styles.spark} aria-hidden="true">
        ✦
      </span>
      {announcement.message}
      {link && <Link href={link[0]}>{link[1]}</Link>}
    </div>
  );
}
