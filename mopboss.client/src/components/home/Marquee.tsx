import { Fragment } from 'react';
import styles from './Marquee.module.css';
import { site } from '@/content/site';

function Run({ items }: { items: readonly string[] }) {
  return (
    <span className={styles.run}>
      {items.map((item) => (
        <Fragment key={item}>
          {item} <span className={styles.star}>✦</span>{' '}
        </Fragment>
      ))}
    </span>
  );
}

/** Tilted black band of scrolling slogans. Decorative: the same words appear elsewhere. */
export async function Marquee() {
  const { home } = await site();
  return (
    <div className={styles.band} aria-hidden="true">
      {(['desktop', 'mobile'] as const).map((size) => (
        <div key={size} className={`display ${styles.track} ${styles[size]}`}>
          <Run items={home.marquee[size]} />
          <Run items={home.marquee[size]} />
        </div>
      ))}
    </div>
  );
}
