'use client';

import Link from 'next/link';
import { useState } from 'react';
import { AdminShell } from '../AdminShell';
import { Icon, type IconName } from '../icons';
import { Notice, PageHead, cx, s } from '../ui';

export type HelpTopic = {
  id: string;
  icon: IconName;
  title: string;
  steps: string[];
  tip?: string;
  link: [href: string, label: string];
};

/** Plain-English how-tos. The same wording is in docs/COMMAND_CENTER_GUIDE.md. */
export const HELP_TOPICS: HelpTopic[] = [
  {
    id: 'new-request',
    icon: 'inbox',
    title: 'Look at a new customer inquiry',
    steps: [
      'Open Inquiries. New ones are at the top, marked New inquiry.',
      'Tap an inquiry to see their message, where they are and how they prefer to be contacted.',
      'Use the Call, Text or Email buttons to get in touch, then log it in the Contact log.',
      'Add a private note if you want to remember something. Customers never see notes.',
    ],
    tip: 'The Home screen shows how many new inquiries are waiting, which follow-ups are due today and your upcoming walkthroughs and cleanings.',
    link: ['/admin/requests', 'Open Inquiries'],
  },
  {
    id: 'status',
    icon: 'check',
    title: 'Move an inquiry along: walkthrough, quote, cleaning',
    steps: [
      'Open the inquiry.',
      'Under "Where this inquiry stands", tap the step it has reached: Contacted, Walkthrough set, Walked through, Quoted, Cleaning set or Done.',
      'Confirm. For a walkthrough or cleaning you can add the date and time; for Quoted, the price you gave after the walkthrough.',
      'Use Job details for the address, walkthrough notes and appointment details once the customer has shared them.',
      'If it isn\'t going ahead, tap "Close or cancel" and say why. You can reopen it later.',
    ],
    tip: "Every change is kept in the inquiry's History, with who made it and when. The website never shows prices.",
    link: ['/admin/requests', 'Open Inquiries'],
  },
  {
    id: 'phone',
    icon: 'phone',
    title: 'Update your phone number',
    steps: [
      'Open Business info.',
      'In Contact, change "Business phone".',
      'Tap Preview to check it, then Publish.',
    ],
    tip: 'Every Call button on your website uses this number, so double-check it before publishing.',
    link: ['/admin/business', 'Open Business info'],
  },
  {
    id: 'services',
    icon: 'sparkle',
    title: 'Add or stop offering a service',
    steps: [
      'Open Services.',
      'To add one, tap "New service", fill in the name, a short description and a short hint, then Done.',
      'To stop offering one, tap Edit and switch off "Offer this service". It disappears from your website and the contact form.',
      'Use the arrows to change the order, then Publish.',
    ],
    tip: 'Past inquiries keep the service name they were sent with, even if you rename or switch it off later.',
    link: ['/admin/services', 'Open Services'],
  },
  {
    id: 'photos',
    icon: 'image',
    title: 'Add before-and-after photos',
    steps: [
      'Open Photos and tap "Upload photos". You can pick several at once from your phone.',
      'Tap each photo, describe what it shows, and switch on "I have the customer\'s permission". Save.',
      'Open Before & after, tap "New pair", choose the room, the before photo and the after photo, then Done.',
      'Preview, then Publish.',
    ],
    tip: "Location and camera details are removed from every photo. Photos stay private until they're in a published pair.",
    link: ['/admin/photos', 'Open Photos'],
  },
  {
    id: 'homepage',
    icon: 'globe',
    title: 'Change the words on your homepage',
    steps: [
      'Open Website pages. Homepage is selected.',
      'Pick a section (for example "Top of page") and change the words.',
      'Leave a box empty to go back to the original wording.',
      'Tap Preview to see the real page, then Publish.',
    ],
    tip: 'For pink words in a headline, put *stars* around them.',
    link: ['/admin/website', 'Open Website pages'],
  },
  {
    id: 'publish',
    icon: 'eye',
    title: 'Preview and publish your changes',
    steps: [
      'Changes are only on your screen until you tap "Save draft" (or Publish).',
      'Tap Preview to open your real website with your changes. Only you can see it. Tap "Exit preview" when done.',
      'Tap Publish and confirm. Visitors see the changes straight away, or within a few minutes — the message tells you which.',
      'Changes & versions lists everything waiting to be published, with a "Publish all" button.',
    ],
    link: ['/admin/changes', 'Open Changes & versions'],
  },
  {
    id: 'restore',
    icon: 'history',
    title: 'Bring back an earlier version',
    steps: [
      'Open the area you changed (for example Website pages or Services).',
      'Tap Versions (on a phone: the ••• button, then Versions).',
      'Choose "Restore as draft" on the version you want.',
      'Preview it, then Publish.',
    ],
    tip: 'Nothing is lost: every published version is kept.',
    link: ['/admin/changes', 'Open Changes & versions'],
  },
  {
    id: 'alert',
    icon: 'bell',
    title: "Fix an inquiry email that didn't send",
    steps: [
      'Open Inquiry alerts. Anything that couldn\'t be emailed to you is listed under "Needs you".',
      "Open the inquiry. The customer's details are safe there, so you can reply to them right away.",
      'Tap "Try sending again", or, if you\'ve already dealt with it, "I handled it another way".',
    ],
    tip: 'If emails keep failing, ask whoever looks after your website to check the email settings.',
    link: ['/admin/alerts', 'Open Inquiry alerts'],
  },
  {
    id: 'password',
    icon: 'lock',
    title: 'Change your password',
    steps: [
      'Open Account & security.',
      'Under Password, enter your current password and a new one, then tap "Change password".',
      'Forgot it? On the sign-in screen tap "Forgot your password?" and follow the email. You still need your authenticator app afterwards.',
    ],
    link: ['/admin/account', 'Open Account & security'],
  },
  {
    id: 'two-step',
    icon: 'shield',
    title: 'Two-step sign-in (your authenticator app)',
    steps: [
      'Each time you sign in, enter the 6-digit code from your authenticator app.',
      'New phone? Open Account & security and tap "Set up on a new phone".',
      'Keep your recovery codes somewhere safe (printed, or in a password manager). Each one works once if you lose your phone. "New recovery codes" makes a fresh set.',
      'Lost your phone? Use a recovery code to sign in, then tap "Sign out everywhere else" and set up your new phone.',
    ],
    link: ['/admin/account', 'Open Account & security'],
  },
];

export function HelpPage() {
  const [query, setQuery] = useState('');
  const q = query.trim().toLowerCase();
  const topics = HELP_TOPICS.filter(
    (t) =>
      !q ||
      t.title.toLowerCase().includes(q) ||
      t.steps.some((x) => x.toLowerCase().includes(q)) ||
      t.tip?.toLowerCase().includes(q),
  );
  return (
    <AdminShell title="Help">
      <PageHead title="Help" sub="Step-by-step answers for everyday jobs." />
      <label className={s.search} style={{ marginBottom: 14 }}>
        <Icon name="search" size={18} />
        <input
          type="search"
          placeholder="What do you want to do?"
          aria-label="Search help"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
        />
      </label>
      {topics.length === 0 && (
        <Notice tone="info">Nothing matched. Try a simpler word, like &quot;photo&quot;.</Notice>
      )}
      <div className={s.stack} style={{ ['--gap' as string]: '10px' }}>
        {topics.map((t) => (
          <details key={t.id} id={t.id} className={cx(s.card, s.help)} open={!!q}>
            <summary>
              <Icon name={t.icon} size={20} />
              <span>{t.title}</span>
            </summary>
            <ol>
              {t.steps.map((step) => (
                <li key={step}>{step}</li>
              ))}
            </ol>
            {t.tip && <p className={cx(s.small, s.muted)}>{t.tip}</p>}
            <Link className={cx(s.btn, s.sm)} href={t.link[0]}>
              {t.link[1]} <Icon name="right" size={16} />
            </Link>
          </details>
        ))}
      </div>
      <p className={cx(s.small, s.muted)} style={{ marginTop: 16 }}>
        Stuck, or something looks wrong? Ask whoever looks after your website. Your customers&apos;
        inquiries are always saved, even when an email can&apos;t be sent.
      </p>
    </AdminShell>
  );
}
