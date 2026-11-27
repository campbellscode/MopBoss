'use client';

import { useState } from 'react';
import { Button, Notice, cx, s } from '../ui';

/** Shows new recovery codes once, with ways to keep them, and asks the user to confirm. */
export function RecoveryCodes({
  codes,
  onDone,
  doneLabel = 'Continue',
}: {
  codes: string[];
  onDone: () => void;
  doneLabel?: string;
}) {
  const [saved, setSaved] = useState(false);
  const [copied, setCopied] = useState(false);
  const text = `Mop Boss Command Center recovery codes\nEach code signs you in once if you lose your phone.\n\n${codes.join('\n')}\n`;

  const download = () => {
    const url = URL.createObjectURL(new Blob([text], { type: 'text/plain' }));
    const a = Object.assign(document.createElement('a'), {
      href: url,
      download: 'mop-boss-recovery-codes.txt',
    });
    a.click();
    URL.revokeObjectURL(url);
  };
  const print = () => {
    const w = window.open('', '_blank', 'width=480,height=640');
    if (!w) return;
    w.document.title = 'Mop Boss recovery codes';
    const pre = w.document.createElement('pre');
    pre.style.font = '16px/1.8 ui-monospace, Consolas, monospace';
    pre.textContent = text;
    w.document.body.appendChild(pre);
    w.print();
  };

  return (
    <div className={s.stack} style={{ ['--gap' as string]: '14px' }}>
      <Notice tone="warn" icon="key">
        Keep these somewhere safe, like a printed page in a drawer. They won&apos;t be shown again.
        Making new codes cancels these.
      </Notice>
      {codes.length > 0 ? (
        <ul className={s.codes} aria-label="Recovery codes">
          {codes.map((c) => (
            <li key={c}>{c}</li>
          ))}
        </ul>
      ) : (
        <p className={s.small}>Your existing recovery codes still work.</p>
      )}
      {codes.length > 0 && (
        <div className={cx(s.row, s.wrap)}>
          <Button small icon="print" onClick={print}>
            Print
          </Button>
          <Button small icon="download" onClick={download}>
            Download
          </Button>
          <Button
            small
            icon="copy"
            onClick={() => navigator.clipboard?.writeText(text).then(() => setCopied(true))}
          >
            {copied ? 'Copied' : 'Copy'}
          </Button>
        </div>
      )}
      {codes.length > 0 && (
        <label className={s.check}>
          <input type="checkbox" checked={saved} onChange={(e) => setSaved(e.target.checked)} />
          I&apos;ve saved my recovery codes somewhere safe.
        </label>
      )}
      <Button variant="primary" block disabled={codes.length > 0 && !saved} onClick={onDone}>
        {doneLabel}
      </Button>
    </div>
  );
}
