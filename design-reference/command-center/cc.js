/*
 * Mop Boss Command Center: interactive design prototype.
 * Everything here is in-memory sample data. Customer names, phone numbers (555-01xx),
 * emails (example.com), references, prices and photos are FICTIONAL. Real business facts
 * are limited to those confirmed in src/content/facts.ts (name, owner, phone); everything
 * Linda has not confirmed is shown empty with guidance. Website copy comes from the live
 * site's content files.
 */
(() => {
  'use strict';

  // ------------------------------------------------------------------ helpers
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => [...r.querySelectorAll(s)];
  const esc = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
  const LOGO = '../brand/mopboss-logo.png';
  const BADGE = '../brand/linda-badge.png';
  const P = {
    home: 'M3 10.5 12 3l9 7.5V20a1 1 0 0 1-1 1h-5v-6h-6v6H4a1 1 0 0 1-1-1z',
    inbox: 'M4 13h4l2 3h4l2-3h4M5 5h14l1 8v6a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1v-6z',
    globe: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM3 12h18M12 3c2.5 2.5 3.5 5.5 3.5 9s-1 6.5-3.5 9c-2.5-2.5-3.5-5.5-3.5-9s1-6.5 3.5-9z',
    image: 'M4 5h16v14H4zM4 16l5-5 4 4 2-2 5 5M15.5 9.5a1.5 1.5 0 1 0 0-.01',
    star: 'm12 3 2.6 5.6 6 .7-4.5 4.1 1.3 6L12 16.4 6.6 19.4l1.3-6L3.4 9.3l6-.7z',
    bell: 'M6 16V11a6 6 0 1 1 12 0v5l2 2H4zM10 20a2 2 0 0 0 4 0',
    gear: 'M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z',
    shield: 'M12 3 4 6v6c0 4.5 3.4 8.3 8 9 4.6-.7 8-4.5 8-9V6zM9 12l2 2 4-4',
    layers: 'm12 3 9 5-9 5-9-5zM3 13l9 5 9-5',
    brush: 'M14 4l6 6-8 8H6v-6zM4 20l2-2',
    phone: 'M5 4h4l2 5-2.5 1.5a11 11 0 0 0 5 5L15 13l5 2v4a2 2 0 0 1-2 2A16 16 0 0 1 3 6a2 2 0 0 1 2-2z',
    mail: 'M4 6h16v12H4zM4 7l8 6 8-6',
    text: 'M4 5h16v11H8l-4 4zM8 9h8M8 12h5',
    search: 'M11 18a7 7 0 1 0 0-14 7 7 0 0 0 0 14zM20 20l-4-4',
    plus: 'M12 5v14M5 12h14',
    check: 'M5 12.5 10 17l9-10',
    x: 'M6 6l12 12M18 6 6 18',
    left: 'M15 5l-7 7 7 7',
    right: 'M9 5l7 7-7 7',
    up: 'M6 15l6-6 6 6',
    down: 'M6 9l6 6 6-6',
    grip: 'M9 6h.01M15 6h.01M9 12h.01M15 12h.01M9 18h.01M15 18h.01',
    eye: 'M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12zM12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z',
    clock: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM12 7v5l3 2',
    alert: 'M12 3 2 20h20zM12 10v4M12 17h.01',
    history: 'M3 12a9 9 0 1 0 3-6.7L3 8M3 3v5h5M12 7v5l3 2',
    logout: 'M15 4h4a1 1 0 0 1 1 1v14a1 1 0 0 1-1 1h-4M10 16l-4-4 4-4M6 12h10',
    upload: 'M12 16V4M7 9l5-5 5 5M4 16v3a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-3',
    more: 'M5 12h.01M12 12h.01M19 12h.01',
    ext: 'M14 4h6v6M20 4l-9 9M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5',
    lock: 'M6 11h12v9H6zM8 11V8a4 4 0 0 1 8 0v3',
    note: 'M5 4h14v12l-4 4H5zM15 20v-4h4M8 9h8M8 13h5',
    money: 'M4 7h16v10H4zM12 14.5a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5zM7 10v.01M17 14v.01',
    cal: 'M4 6h16v14H4zM4 10h16M8 3v4M16 3v4',
    menu: 'M4 7h16M4 12h16M4 17h16',
    sparkle: 'M12 3c.5 4 1.5 5 5.5 5.5-4 .5-5 1.5-5.5 5.5-.5-4-1.5-5-5.5-5.5C10.5 8 11.5 7 12 3zM18 14c.3 2 .8 2.6 2.8 2.9-2 .3-2.5.9-2.8 2.9-.3-2-.8-2.6-2.8-2.9 2-.3 2.5-.9 2.8-2.9z',
    megaphone: 'M3 11v3l11 5V6L3 11zM14 8a4 4 0 0 1 0 8M6 15l1 5h3l-1-4',
    refresh: 'M4 12a8 8 0 0 1 14-5.3L20 9M20 4v5h-5M20 12a8 8 0 0 1-14 5.3L4 15M4 20v-5h5',
    archive: 'M4 5h16v4H4zM5 9v10h14V9M10 13h4',
    device: 'M7 3h10v18H7zM11 18h2',
    key: 'M15 7a4 4 0 1 1-3.4 6.1L4 21H3v-3l1-1h2v-2h2l1.9-1.9A4 4 0 0 1 15 7zM16 8h.01',
    user: 'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 21a8 8 0 0 1 16 0',
  };
  const I = (name, cls = '') =>
    `<svg class="${cls}" width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="${P[name] || P.sparkle}"/></svg>`;
  const clone = (o) => JSON.parse(JSON.stringify(o));

  // ------------------------------------------------------------------ sample data (fictional)
  const LIFECYCLE = ['New', 'Contacted', 'Quoted', 'Scheduled', 'Completed'];
  const STATUS_HELP = {
    New: 'Just came in. Nobody has replied yet.',
    Contacted: "You've been in touch. Waiting to send a price.",
    Quoted: "You've sent a price. Waiting for a yes.",
    Scheduled: 'The job is booked.',
    Completed: 'The job is done.',
    Cancelled: "This one isn't going ahead.",
  };
  const SERVICES = ['Residential Cleaning', 'Deep Cleaning', 'Move-In / Move-Out', 'Recurring Housekeeping', 'Specialty Cleaning'];

  const q = (o) => ({ activity: [], price: null, notes: [], ...o });
  const S = {
    route: '',
    device: 'desktop',
    signedIn: false,
    filter: { q: '', status: 'All', service: 'All', range: 'Any time' },
    ntab: 'attention',
    settingsTab: 'business',
    page: 'home',
    section: 'hero',
    mediaSel: 'm1',
    quotes: [
      q({ ref: 'MB-7K3Q9X', name: 'Dana Whitfield', phone: '(513) 555-0142', email: 'dana.w@example.com', service: 'Deep Cleaning', property: 'House', beds: 3, baths: 2, size: '2,000 to 3,000', freq: 'One-time', zip: '45202', message: 'Two cats who hide under the beds. Side door is easiest.', status: 'New', received: 'Today, 9:14 AM', day: 0, notif: 'Delivered', notifAt: 'Today, 9:15 AM',
        activity: [{ t: 'Today, 9:15 AM', k: 'sys', w: 'Request emailed to you' }, { t: 'Today, 9:14 AM', k: 'sys', w: 'Request received from the website' }] }),
      q({ ref: 'MB-4HP2RT', name: 'Marcus Bell', phone: '(513) 555-0118', email: 'm.bell@example.com', service: 'Recurring Housekeeping', property: 'Townhome', beds: 2, baths: 2, size: '1,000 to 2,000', freq: 'Every two weeks', zip: '45209', message: 'Looking for someone regular, ideally Thursdays.', status: 'New', received: 'Today, 7:52 AM', day: 0, notif: 'Failed', failReason: "The email service didn't accept the message. This usually means the email settings need attention.", attempts: 8,
        activity: [{ t: 'Today, 9:01 AM', k: 'sys', w: "Couldn't email this request to you after 8 tries" }, { t: 'Today, 7:52 AM', k: 'sys', w: 'Request received from the website' }] }),
      q({ ref: 'MB-9WQ6LD', name: 'Priya Nair', phone: null, email: 'priya.n@example.com', service: 'Move-In / Move-Out', property: 'Apartment or condo', beds: 1, baths: 1, size: 'Under 1,000 sq ft', freq: 'One-time', zip: '45219', message: 'Moving out on the 15th. Need it spotless for the deposit.', status: 'New', received: 'Yesterday, 6:30 PM', day: 1, notif: 'Waiting', notifNext: 'in about 2 minutes',
        activity: [{ t: 'Yesterday, 6:30 PM', k: 'sys', w: 'Request received from the website' }] }),
      q({ ref: 'MB-2MJ8VC', name: 'Theo Alvarez', phone: '(513) 555-0177', email: null, service: 'Residential Cleaning', property: 'House', beds: 4, baths: 3, size: '3,000+', freq: 'Weekly', zip: '45242', message: '', status: 'Contacted', received: 'Mon, Nov 24', day: 3, notif: 'Delivered', followUp: 'Today',
        notes: [{ t: 'Mon, Nov 24, 4:10 PM', w: 'Prefers texts after 5pm. Wants a walkthrough first.' }],
        activity: [{ t: 'Mon, Nov 24, 4:10 PM', k: 'note', w: 'Private note added', body: 'Prefers texts after 5pm. Wants a walkthrough first.' }, { t: 'Mon, Nov 24, 4:05 PM', k: 'follow', w: 'Called · Left a voicemail · Follow up today' }, { t: 'Mon, Nov 24, 4:04 PM', k: 'status', w: 'Status changed from New to Contacted' }, { t: 'Mon, Nov 24, 11:20 AM', k: 'sys', w: 'Request received from the website' }] }),
      q({ ref: 'MB-6TR4NB', name: 'Grace Okafor', phone: '(513) 555-0163', email: 'grace.o@example.com', service: 'Deep Cleaning', property: 'House', beds: 3, baths: 2, size: '1,000 to 2,000', freq: 'One-time', zip: '45208', message: 'Spring-clean level, before family visits.', status: 'Contacted', received: 'Sun, Nov 23', day: 4, notif: 'Delivered', followUp: 'Fri, Nov 28',
        activity: [{ t: 'Sun, Nov 23, 2:00 PM', k: 'status', w: 'Status changed from New to Contacted' }] }),
      q({ ref: 'MB-8YK5FS', name: 'Owen Park', phone: '(513) 555-0105', email: 'owen.park@example.com', service: 'Deep Cleaning', property: 'House', beds: 2, baths: 1, size: '1,000 to 2,000', freq: 'One-time', zip: '45206', message: '', status: 'Quoted', received: 'Thu, Nov 20', day: 7, notif: 'Delivered', price: '240',
        activity: [{ t: 'Fri, Nov 21, 10:15 AM', k: 'status', w: 'Status changed from Contacted to Quoted · Quoted $240' }] }),
      q({ ref: 'MB-3LD7QE', name: 'Sofia Russo', phone: '(513) 555-0190', email: 'sofia.r@example.com', service: 'Recurring Housekeeping', property: 'Apartment or condo', beds: 2, baths: 1, size: 'Under 1,000 sq ft', freq: 'Every two weeks', zip: '45202', message: '', status: 'Quoted', received: 'Tue, Nov 18', day: 9, notif: 'Delivered', price: '135', activity: [] }),
      q({ ref: 'MB-5BN9HA', name: 'Helen Brooks', phone: '(513) 555-0131', email: 'helen.b@example.com', service: 'Move-In / Move-Out', property: 'House', beds: 3, baths: 2, size: '2,000 to 3,000', freq: 'One-time', zip: '45230', message: '', status: 'Scheduled', received: 'Fri, Nov 14', day: 13, notif: 'Delivered', price: '320', when: 'Wed, Dec 3, 9:00 AM', activity: [] }),
      q({ ref: 'MB-1CX3WP', name: 'Jamal Carter', phone: '(513) 555-0154', email: null, service: 'Residential Cleaning', property: 'Townhome', beds: 2, baths: 2, size: '1,000 to 2,000', freq: 'One-time', zip: '45211', message: '', status: 'Completed', received: 'Mon, Nov 10', day: 17, notif: 'Delivered', price: '160', activity: [] }),
      q({ ref: 'MB-7PV2GM', name: 'Ruth Lindqvist', phone: '(513) 555-0122', email: 'ruth.l@example.com', service: 'Specialty Cleaning', property: 'Something else', beds: 0, baths: 1, size: 'Not sure', freq: 'One-time', zip: '45227', message: 'Small office above a shop.', status: 'Completed', received: 'Thu, Nov 6', day: 21, notif: 'Handled', handledHow: 'Phoned Linda directly', activity: [] }),
      q({ ref: 'MB-4ZE6KJ', name: 'Ben Foster', phone: '(513) 555-0109', email: 'ben.f@example.com', service: 'Residential Cleaning', property: 'House', beds: 3, baths: 2, size: '2,000 to 3,000', freq: 'Monthly', zip: '45244', message: '', status: 'Cancelled', received: 'Mon, Nov 3', day: 24, notif: 'Delivered', cancelReason: 'Found another option', activity: [] }),
    ],
    services: [
      { id: 'svc_residential', name: 'Residential Cleaning', summary: 'The regular reset for kitchens, baths, floors and everything in between.', price: '', inclusions: [], web: true, quote: true, used: 41 },
      { id: 'svc_deep', name: 'Deep Cleaning', summary: 'Top-to-bottom detail for homes that need the full boss treatment.', price: '', inclusions: [], web: true, quote: true, used: 28 },
      { id: 'svc_move', name: 'Move-In / Move-Out', summary: 'Hand over the keys, or pick them up, with the place spotless.', price: '', inclusions: [], web: true, quote: true, used: 12 },
      { id: 'svc_recurring', name: 'Recurring Housekeeping', summary: 'A standing date with a clean house, on a schedule that suits you.', price: '', inclusions: [], web: true, quote: true, used: 19 },
      { id: 'svc_specialty', name: 'Specialty Cleaning', summary: 'Got something particular? Ask the boss.', price: '', inclusions: [], web: true, quote: true, used: 6 },
    ],
    gallery: [
      { id: 'g1', title: 'Kitchen deep clean', category: 'Kitchens', kind: 'real', caption: 'Deep Cleaning', altB: 'Kitchen counter with dishes and crumbs before cleaning', altA: 'The same counter, clear and polished', permission: true, published: true },
      { id: 'g2', title: 'Bathroom refresh', category: 'Bathrooms', kind: 'real', caption: '', altB: 'Shower with soap scum', altA: '', permission: false, published: false },
      { id: 'g3', title: 'The Clean Sweep (demonstration)', category: 'Demonstrations', kind: 'illus', caption: 'Illustration of a typical result', altB: 'Drawn room before', altA: 'Drawn room after', permission: true, published: true },
    ],
    media: [
      { id: 'm1', file: 'linda-badge.png', real: BADGE, alt: 'Linda Tucker, Expert Housekeeper, in her Mop Boss badge', size: '1200 × 1200', cat: 'Brand', used: ['About page · Founder photo', 'Homepage · Founder spotlight'] },
      { id: 'm2', file: 'mopboss-logo.png', real: LOGO, alt: 'Mop Boss logo', size: '1600 × 900', cat: 'Brand', used: ['Every page · Header'] },
      { id: 'm3', file: 'kitchen-before.jpg', alt: 'Kitchen counter with dishes and crumbs before cleaning', size: '4032 × 3024', cat: 'Gallery', used: ['Gallery · Kitchen deep clean'] },
      { id: 'm4', file: 'kitchen-after.jpg', alt: 'The same counter, clear and polished', size: '4032 × 3024', cat: 'Gallery', after: true, used: ['Gallery · Kitchen deep clean'] },
      { id: 'm5', file: 'bathroom-before.heic', alt: 'Shower with soap scum', size: '3024 × 4032', cat: 'Gallery', used: ['Gallery · Bathroom refresh (unpublished)'] },
      { id: 'm6', file: 'bathroom-after.heic', alt: '', size: '3024 × 4032', cat: 'Gallery', after: true, used: [] },
    ],
    testimonials: [
      { id: 't1', quote: 'Sample text only. Real testimonials are added from what customers actually say.', name: 'Sample', area: 'Example area', date: 'Nov 2026', how: 'Email', when: 'Nov 12, 2026', exact: true, published: false, sample: true },
    ],
    announcements: [
      { id: 'a1', text: 'Holiday bookings are open. Ask about December dates.', start: 'Dec 1, 2026', end: 'Dec 24, 2026', state: 'Scheduled', link: 'Quote page', sample: true },
      { id: 'a2', text: 'Fall refresh dates available.', start: 'Oct 1, 2026', end: 'Oct 31, 2026', state: 'Ended', link: 'Quote page', sample: true },
    ],
    sessions: [
      { id: 's1', what: 'iPhone · Safari', where: 'This device', when: 'Active now', current: true },
      { id: 's2', what: 'Windows laptop · Chrome', where: 'Signed in Nov 22', when: 'Last used yesterday' },
    ],
    pending: [
      { id: 'p1', area: 'Homepage', what: 'Hero: shorter phone description', when: 'Draft saved today, 10:41 AM' },
      { id: 'p2', area: 'Services', what: 'Deep Cleaning: added 3 inclusions', when: 'Draft saved yesterday, 8:02 PM' },
    ],
    versions: [
      { id: 'v5', when: 'Today, 8:02 AM', what: 'Homepage · Final call to action', who: 'Linda' },
      { id: 'v4', when: 'Nov 25, 3:40 PM', what: 'Business info · Phone number checked', who: 'Linda' },
      { id: 'v3', when: 'Nov 21, 9:12 AM', what: 'Gallery · Published "Kitchen deep clean"', who: 'Linda' },
      { id: 'v2', when: 'Nov 18, 6:55 PM', what: 'Services · Reordered', who: 'Linda' },
      { id: 'v1', when: 'Nov 15, 10:00 AM', what: 'First version (imported from the current website)', who: 'Setup' },
    ],
    edit: { dirty: false, draft: true },
  };

  // Website content. Homepage values are the live site's copy; About is empty until Linda writes it.
  const CONTENT = {
    home: {
      label: 'Homepage',
      sections: [
        { id: 'hero', label: 'Top of page (hero)', fields: [
          { id: 'h1', label: 'Headline', value: "We don't just clean.", max: 40, hint: 'Short and bold. Shows in big black letters.' },
          { id: 'h2', label: 'Second line (pink accent)', value: 'We run this mess.', max: 40, hint: 'The first two words appear in pink italic.' },
          { id: 'lead', label: 'Description', type: 'area', value: 'Professional housekeeping with boss-level standards. You book in minutes, we show up ready, and your home gets the kind of clean you can see from the doorway.', max: 220 },
          { id: 'leadM', label: 'Shorter description for phones', type: 'area', value: 'Professional housekeeping with boss-level standards. Book in minutes. Come home to spotless.', max: 110, hint: 'Phones show this instead, so it fits above the button.' },
          { id: 'cta', label: 'Main button', value: 'Get the Boss Treatment', max: 26 },
          { id: 'cta2', label: 'Second button', value: 'Explore our services', max: 26 },
        ] },
        { id: 'intro', label: 'Introduction', fields: [
          { id: 'ie', label: 'Small heading', value: 'What we do', max: 30 },
          { id: 'ib', label: 'Introduction text', type: 'area', value: '', ph: 'The text currently on the website appears here.', max: 260 },
        ] },
        { id: 'values', label: 'Value propositions', list: ['Book fast.', 'Relax harder.', 'Come home to wow.'] },
        { id: 'featured', label: 'Featured services', featured: true },
        { id: 'why', label: 'Why Mop Boss', fields: [
          { id: 'we', label: 'Small heading', value: 'Why Mop Boss?', max: 30 },
          { id: 'wb', label: 'Introduction', type: 'area', value: 'Anyone can push a mop around. Running a home like a boss takes standards. These are ours.', max: 200 },
        ], list: ['Details are the job.', 'Your home, respected.', 'Straight talk.', 'Finished means finished.'] },
        { id: 'founder', label: 'Founder spotlight', fields: [
          { id: 'fb', label: 'About Linda (short)', type: 'area', value: 'Linda Tucker is the Expert Housekeeper behind Mop Boss. Her name is on the badge and her standards are in every room.', max: 200 },
          { id: 'fn', label: "Linda's note", type: 'rich', value: '', ph: 'A few sentences in your own words. This is waiting for you.', max: 400 },
        ], photo: true },
        { id: 'booking', label: 'How booking works', list: ['Tell us about your place', 'Get your quote', 'Get the Boss Treatment'] },
        { id: 'final', label: 'Final call to action', fields: [
          { id: 'ch', label: 'Heading', value: 'Ready for the Boss Treatment?', max: 40 },
          { id: 'cb', label: 'Text', type: 'area', value: 'Tell us about your place. It takes about two minutes, and the mess stops being your problem.', max: 160 },
        ] },
      ],
    },
    about: {
      label: 'About',
      sections: [
        { id: 'bio', label: 'Founder biography', fields: [{ id: 'bio', label: 'Your story', type: 'rich', value: '', ph: 'Write it in your own words: how you started, what you care about. 2 to 4 short paragraphs.', max: 1200 }], photo: true },
        { id: 'msg', label: 'Personal message', fields: [{ id: 'msg', label: 'A message to customers', type: 'rich', value: '', ph: 'Speak directly to the people reading. Optional.', max: 500 }] },
        { id: 'pull', label: 'Pull quote', fields: [{ id: 'pq', label: 'One line people will remember', value: '', ph: 'Something you actually say.', max: 90 }] },
        { id: 'story', label: 'Business story', fields: [{ id: 'st', label: 'How Mop Boss began', type: 'rich', value: '', ph: 'When and why you started. Only what is true.', max: 900 }] },
        { id: 'creds', label: 'Credentials & experience', list: [], empty: 'Add only credentials you hold (for example, insurance or certifications). Each one can show on the About page.' },
        { id: 'vals', label: 'Business values', list: [], empty: 'Short statements you stand behind, like "Finished means finished."' },
      ],
    },
  };
  const PUBLISHED = clone(CONTENT);

  // ------------------------------------------------------------------ routing
  const SCREENS = [
    ['#/login', '1 · Sign in & account recovery'],
    ['#/dashboard', '2 · Dashboard'],
    ['#/requests', '3 · Quote requests'],
    ['#/requests/MB-4HP2RT', '4 · Quote request detail'],
    ['#/website/home', '5 · Website content editor'],
    ['#/services', '6 · Services'],
    ['#/gallery', '7 · Gallery'],
    ['#/media', '8 · Photos & files (media library)'],
    ['#/testimonials', '9 · Testimonials'],
    ['#/settings', '10 · Business info & announcements'],
    ['#/notifications', '11 · Request alerts (notification center)'],
    ['#/account', '12 · Account & security'],
    ['phone:#/dashboard', '13a · Phone: dashboard'],
    ['phone:#/requests/MB-7K3Q9X', '13b · Phone: quote request detail'],
    ['#/publishing', '14 · Drafts, preview & publishing'],
  ];

  const counts = () => {
    const by = (s) => S.quotes.filter((x) => x.status === s).length;
    return {
      New: by('New'), Contacted: by('Contacted'), Quoted: by('Quoted'), Scheduled: by('Scheduled'), Completed: by('Completed'),
      attention: S.quotes.filter((x) => x.notif === 'Failed').length,
      followToday: S.quotes.filter((x) => x.followUp === 'Today').length,
      pending: S.pending.length,
    };
  };

  function navItems() {
    const c = counts();
    return [
      { g: null, items: [{ href: '#/dashboard', key: 'dashboard', icon: 'home', label: 'Home' }] },
      { g: 'Customers', items: [
        { href: '#/requests', key: 'requests', icon: 'inbox', label: 'Quote requests', badge: c.New },
        { href: '#/notifications', key: 'notifications', icon: 'bell', label: 'Request alerts', badge: c.attention },
      ] },
      { g: 'Your website', items: [
        { href: '#/website/home', key: 'website', icon: 'globe', label: 'Pages' },
        { href: '#/services', key: 'services', icon: 'brush', label: 'Services' },
        { href: '#/gallery', key: 'gallery', icon: 'sparkle', label: 'Gallery' },
        { href: '#/testimonials', key: 'testimonials', icon: 'star', label: 'Testimonials' },
        { href: '#/media', key: 'media', icon: 'image', label: 'Photos & files' },
        { href: '#/settings', key: 'settings', icon: 'gear', label: 'Business info' },
        { href: '#/publishing', key: 'publishing', icon: 'layers', label: 'Changes & versions', badge: c.pending },
      ] },
      { g: 'You', items: [{ href: '#/account', key: 'account', icon: 'shield', label: 'Account & security' }] },
    ];
  }

  function shell(key, title, body) {
    const groups = navItems();
    const side = groups
      .map((grp) => `${grp.g ? `<div class="group">${grp.g}</div>` : ''}${grp.items
        .map((n) => `<a href="${n.href}" ${n.key === key ? 'aria-current="page"' : ''}>${I(n.icon)}<span>${n.label}</span>${n.badge ? `<span class="badge" aria-label="${n.badge} need attention">${n.badge}</span>` : ''}</a>`)
        .join('')}`)
      .join('');
    const c = counts();
    const tabs = [
      { href: '#/dashboard', key: 'dashboard', icon: 'home', label: 'Home' },
      { href: '#/requests', key: 'requests', icon: 'inbox', label: 'Requests', badge: c.New },
      { href: '#/website/home', key: 'website', icon: 'globe', label: 'Website' },
      { href: '#/gallery', key: 'gallery', icon: 'image', label: 'Photos' },
    ];
    const inTabs = tabs.some((t) => t.key === key);
    return `
      <div class="shell">
        <nav class="side" aria-label="Main">
          <div class="brand"><img src="${LOGO}" alt="Mop Boss" /><small>Command Center</small></div>
          ${side}
          <div class="me">${avatar()}<div class="grow"><b class="small" style="color:var(--ink)">Linda Tucker</b><div class="tiny muted">Owner</div></div>
            <button class="icon-btn sm" data-act="logout" aria-label="Sign out">${I('logout')}</button></div>
        </nav>
        <div class="main">
          <header class="topbar">
            <span class="brand"><img src="${LOGO}" alt="Mop Boss Command Center" /></span>
            <span class="grow"></span>
            <a class="btn sm ghost" href="#" data-act="view-site">${I('ext')}<span>View website</span></a>
            <a class="icon-btn" href="#/notifications" aria-label="Request alerts${c.attention ? `, ${c.attention} need attention` : ''}" style="position:relative">${I('bell')}${c.attention ? '<span class="badge" style="position:absolute;top:-6px;right:-6px">' + c.attention + '</span>' : ''}</a>
          </header>
          <main class="content" id="main" tabindex="-1" aria-label="${esc(title)}">${body}</main>
          <nav class="tabbar" aria-label="Main">
            ${tabs.map((t) => `<a href="${t.href}" ${t.key === key ? 'aria-current="page"' : ''}><span class="ico-wrap">${I(t.icon)}</span>${t.label}${t.badge ? `<span class="badge">${t.badge}</span>` : ''}</a>`).join('')}
            <a href="#" data-act="more" ${!inTabs ? 'aria-current="page"' : ''}><span class="ico-wrap">${I('menu')}</span>More</a>
          </nav>
        </div>
      </div>`;
  }
  const avatar = () => `<span style="display:grid;place-items:center;width:36px;height:36px;border-radius:50%;background:var(--pink);border:2px solid var(--ink);font-weight:700;color:var(--ink);flex:none">LT</span>`;
  const head = (title, sub, actions = '') => `<div class="page-head"><div class="titles"><h1>${title}</h1>${sub ? `<p>${sub}</p>` : ''}</div>${actions ? `<div class="actions">${actions}</div>` : ''}</div>`;
  const chip = (s) => `<span class="chip dot st-${s}">${s}</span>`;
  const NOTIF = {
    Delivered: ['nt-ok', 'check', 'Emailed to you'],
    Waiting: ['nt-wait', 'clock', 'Sending soon'],
    Failed: ['nt-bad', 'alert', 'Not emailed: needs you'],
    Handled: ['nt-hand', 'check', 'Handled another way'],
  };
  const nchip = (n) => { const [c, i, l] = NOTIF[n]; return `<span class="chip ${c}">${I(i)}${l}</span>`; };
  const toggle = (act, id, label, on, disabled = false, extra = '') =>
    `<label class="switch"><input type="checkbox" data-act="${act}" data-id="${id}" ${on ? 'checked' : ''} ${disabled ? 'disabled' : ''} ${extra}/><span class="track"></span><span>${label}</span></label>`;

  // ------------------------------------------------------------------ 1. sign in & recovery
  function viewLogin(step) {
    const card = {
      '': `
        <h1>Welcome back</h1>
        <p class="sub">Sign in to manage Mop Boss.</p>
        <form data-form="login" novalidate>
          <div class="field"><label for="em">Email</label><input class="input" id="em" type="email" autocomplete="username" value="linda@example.com" required /></div>
          <div class="field"><label for="pw">Password</label>
            <div class="pw"><input class="input" id="pw" type="password" autocomplete="current-password" value="sample-password" required />
            <button type="button" class="icon-btn sm" data-act="show-pw" aria-label="Show password" style="border:0">${I('eye')}</button></div></div>
          <div class="row between" style="margin:12px 0 18px"><label class="check"><input type="checkbox" /> Keep me signed in on this device</label></div>
          <button class="btn primary block" type="submit">Sign in</button>
          <p class="small muted" style="text-align:center;margin-top:16px"><a href="#/login/forgot">Forgot your password?</a></p>
        </form>`,
      error: `
        <h1>Welcome back</h1><p class="sub">Sign in to manage Mop Boss.</p>
        <div class="notice bad" role="alert">${I('alert')}<span>That email and password don't match. Check them and try again.</span></div>
        <form data-form="login" novalidate style="margin-top:14px">
          <div class="field"><label for="em">Email</label><input class="input" id="em" type="email" value="linda@example.com" /></div>
          <div class="field"><label for="pw">Password</label><input class="input" id="pw" type="password" aria-invalid="true" aria-describedby="pwe" /><span id="pwe" class="err">${I('alert')}Wrong password</span></div>
          <button class="btn primary block" type="submit" style="margin-top:18px">Sign in</button>
          <p class="small muted" style="text-align:center;margin-top:16px"><a href="#/login/forgot">Forgot your password?</a></p>
        </form>`,
      locked: `
        <h1>Let's take a breather</h1><p class="sub">Too many attempts to sign in.</p>
        <div class="notice warn" role="alert">${I('lock')}<span>For your security, sign-in is paused for <b>15 minutes</b>. If this wasn't you, reset your password. We've emailed you about it.</span></div>
        <a class="btn block" href="#/login/forgot" style="margin-top:16px">Reset my password</a>`,
      code: `
        <h1>Check your authenticator app</h1>
        <p class="sub">Enter the 6-digit code for Mop Boss.</p>
        <form data-form="code">
          <div class="otp" role="group" aria-label="6-digit code" style="justify-content:center">
            ${[1, 2, 3, 4, 5, 6].map((n) => `<input inputmode="numeric" maxlength="1" aria-label="Digit ${n}" value="${'482913'[n - 1]}" />`).join('')}</div>
          <label class="check" style="margin:16px 0"><input type="checkbox" /> Don't ask again on this device for 30 days</label>
          <button class="btn primary block" type="submit">Continue</button>
        </form>
        <p class="small muted" style="text-align:center;margin-top:16px">Lost your phone? <a href="#/login/recovery">Use a recovery code</a></p>`,
      recovery: `
        <h1>Use a recovery code</h1><p class="sub">One of the codes you saved when you turned on two-step sign-in. Each code works once.</p>
        <form data-form="code"><div class="field"><label for="rc">Recovery code</label><input class="input" id="rc" autocomplete="one-time-code" value="7QK2-M9XD" style="letter-spacing:.12em;font-family:ui-monospace,Consolas,monospace" /></div>
        <button class="btn primary block" style="margin-top:16px" type="submit">Continue</button></form>
        <p class="small muted" style="text-align:center;margin-top:16px"><a href="#/login/code">Back to the app code</a></p>`,
      forgot: `
        <h1>Reset your password</h1><p class="sub">We'll email you a link. It works for 30 minutes.</p>
        <form data-form="forgot"><div class="field"><label for="fe">Your email</label><input class="input" id="fe" type="email" autocomplete="username" value="linda@example.com" /></div>
        <button class="btn primary block" style="margin-top:16px" type="submit">Email me a reset link</button></form>
        <p class="small muted" style="text-align:center;margin-top:16px"><a href="#/login">Back to sign in</a></p>`,
      sent: `
        <h1>Check your email</h1>
        <div class="notice ok">${I('mail')}<span>If that address has an account, a reset link is on its way. For your privacy we say this either way.</span></div>
        <p class="small muted" style="margin-top:14px">You'll choose a new password, then sign in with your two-step code as usual. All other devices are signed out.</p>
        <a class="btn block" href="#/login" style="margin-top:16px">Back to sign in</a>`,
    }[step || ''];
    return `
      <div class="auth">
        <div style="width:100%;max-width:420px">
          <div class="card">
            <div class="logo"><img src="${LOGO}" alt="Mop Boss" /><span class="eyebrow">Command Center</span></div>
            ${card}
          </div>
          <p class="tiny muted" style="text-align:center;margin-top:14px">${I('lock', '').replace('<svg', '<svg width="12" height="12" style="vertical-align:-1px"')} Private area. Accounts are created by the owner only; there is no sign-up.</p>
          <div class="auth-demo" aria-label="Prototype states">
            ${[['', 'Sign in'], ['error', 'Wrong password'], ['locked', 'Locked'], ['code', 'Two-step code'], ['recovery', 'Recovery code'], ['forgot', 'Forgot password'], ['sent', 'Email sent']]
              .map(([k, l]) => `<a class="btn sm ${k === (step || '') ? 'dark' : ''}" href="#/login${k ? '/' + k : ''}">${l}</a>`).join('')}
          </div>
        </div>
      </div>`;
  }

  // ------------------------------------------------------------------ 2. dashboard
  function viewDashboard() {
    const c = counts();
    const failed = S.quotes.find((x) => x.notif === 'Failed');
    const pipe = [
      ['New', c.New, 'New requests'], ['Contacted', c.Contacted, 'Awaiting follow-up'], ['Quoted', c.Quoted, 'Price sent'],
      ['Scheduled', c.Scheduled, 'Booked jobs'], ['Completed', c.Completed, 'Done (last 30 days)'],
    ];
    const recent = [
      ['inbox', `<b>Dana Whitfield</b> asked for Deep Cleaning`, 'Today, 9:14 AM', '#/requests/MB-7K3Q9X'],
      ['alert', `Request <b>MB-4HP2RT</b> couldn't be emailed to you`, 'Today, 9:01 AM', '#/notifications'],
      ['inbox', `<b>Marcus Bell</b> asked for Recurring Housekeeping`, 'Today, 7:52 AM', '#/requests/MB-4HP2RT'],
      ['globe', `You published the homepage's final call to action`, 'Today, 8:02 AM', '#/publishing'],
      ['money', `You quoted <b>Owen Park</b> $240`, 'Fri, Nov 21', '#/requests/MB-8YK5FS'],
    ];
    const needed = ['Public email address', 'Business hours', 'Areas you serve', 'Before & after photos', 'Your story (About page)', "What's included in each service"];
    return shell('dashboard', 'Home', `
      <div class="hello">
        <div class="grow"><p class="eyebrow">Thursday, November 27</p><h1 style="margin-top:6px">Good morning, <span class="accent">Linda</span></h1></div>
        <div class="row wrap"><a class="btn" href="#/requests">${I('inbox')}All requests</a><a class="btn primary" href="#" data-act="view-site">${I('ext')}View website</a></div>
      </div>
      <div class="grid g-main">
        <div class="stack" style="--gap:14px">
          <section class="card ink pad" aria-labelledby="today-h">
            <div class="card-head"><h2 id="today-h">Needs you today</h2><span class="sample">Sample data</span></div>
            <div class="today">
              <a href="#/requests" data-filter="New"><span class="num">${c.New}</span><span class="grow"><b>New quote requests</b><small>Reply soon. The oldest came in yesterday evening.</small></span>${I('right')}</a>
              <a href="#/requests/MB-2MJ8VC"><span class="num ${c.followToday ? '' : 'zero'}">${c.followToday}</span><span class="grow"><b>Follow-up due today</b><small>Theo Alvarez · you left a voicemail on Monday</small></span>${I('right')}</a>
              <a href="#/notifications"><span class="num ${c.attention ? '' : 'zero'}">${c.attention}</span><span class="grow"><b>Request not emailed to you</b><small>${failed ? 'It is safe here. Open it to reply.' : 'All caught up.'}</small></span>${I('right')}</a>
            </div>
          </section>
          <section aria-labelledby="pipe-h">
            <div class="card-head" style="margin:6px 0 10px"><h2 id="pipe-h">Your requests at a glance</h2><a class="small" href="#/requests">See all</a></div>
            <div class="pipe">${pipe.map(([s, n, l]) => `<a href="#/requests" data-filter="${s}">${chip(s)}<div class="n">${n}</div><div class="l">${l}</div></a>`).join('')}</div>
          </section>
          <section class="card pad" aria-labelledby="act-h">
            <div class="card-head"><h2 id="act-h">Recent activity</h2></div>
            <ul class="feed">${recent.map(([ic, w, t, h]) => `<li><span class="dot">${I(ic)}</span><div class="grow"><a href="${h}" style="color:var(--ink);text-decoration:none">${w}</a><div class="tiny muted">${t}</div></div></li>`).join('')}</ul>
          </section>
        </div>
        <div class="stack" style="--gap:14px">
          <section class="card pad" aria-labelledby="qa-h">
            <div class="card-head"><h2 id="qa-h">Quick actions</h2></div>
            <div class="quick">
              <a href="#/gallery" data-act="add-pair">${I('upload')}Add before & after photos</a>
              <a href="#/website/home">${I('globe')}Edit homepage</a>
              <a href="#/settings" data-act="go-ann">${I('megaphone')}Post an announcement</a>
              <a href="#/testimonials">${I('star')}Add a testimonial</a>
            </div>
          </section>
          <section class="card pad" aria-labelledby="em-h">
            <div class="card-head"><h2 id="em-h">Request alerts</h2><a class="small" href="#/notifications">Details</a></div>
            <div class="stack" style="--gap:8px">
              <div class="row between"><span class="row">${nchip('Delivered')}</span><b>${S.quotes.filter((x) => x.notif === 'Delivered').length}</b></div>
              <div class="row between"><span class="row">${nchip('Waiting')}</span><b>${S.quotes.filter((x) => x.notif === 'Waiting').length}</b></div>
              <div class="row between"><span class="row">${nchip('Failed')}</span><b>${c.attention}</b></div>
            </div>
            <p class="tiny muted" style="margin-top:10px">Every request is saved the moment it's sent, even when an email can't go out.</p>
          </section>
          <section class="card pad pinked" aria-labelledby="site-h">
            <div class="card-head"><h2 id="site-h">Finish your website</h2></div>
            <p class="small">28 details are still waiting for you. Until they're filled in, those parts of the site stay hidden. Nothing is made up.</p>
            <div class="meter" style="margin:12px 0 4px" role="img" aria-label="0 of 28 details added"><span style="width:4%"></span></div>
            <p class="tiny muted">0 of 28 added</p>
            <ul class="checklist" style="margin-top:8px">${needed.map((n) => `<li><span class="box" aria-hidden="true"></span><span class="grow">${n}</span>${I('right', '').replace('<svg', '<svg width="16" height="16"')}</li>`).join('')}</ul>
            <a class="btn sm" href="#/settings" style="margin-top:10px">Start with business info</a>
          </section>
        </div>
      </div>`);
  }

  // ------------------------------------------------------------------ 3. quote requests list
  function filtered() {
    const f = S.filter;
    const needle = f.q.trim().toLowerCase();
    const digits = needle.replace(/\D/g, '');
    return S.quotes.filter((x) => {
      if (f.status !== 'All' && x.status !== f.status) return false;
      if (f.service !== 'All' && x.service !== f.service) return false;
      if (f.range === 'Last 7 days' && x.day > 7) return false;
      if (f.range === 'Last 30 days' && x.day > 30) return false;
      if (!needle) return true;
      const hay = [x.ref, x.name, x.email].join(' ').toLowerCase();
      return hay.includes(needle) || (digits.length >= 3 && (x.phone || '').replace(/\D/g, '').includes(digits));
    });
  }
  function requestRows() {
    const rows = filtered();
    if (!rows.length)
      return `<div class="empty">${I('search')}<h3>No requests match</h3><p class="small muted" style="margin-top:6px">Try a different name, or clear the filters.</p><button class="btn sm" style="margin-top:12px" data-act="clear-filters">Clear filters</button></div>`;
    const flag = (x) => (x.notif === 'Failed' ? `<span class="flag">${I('alert')}Not emailed to you</span>` : x.followUp === 'Today' ? `<span class="flag" style="color:var(--warn)">${I('clock')}Follow up today</span>` : '');
    return `
      <ul class="rlist adaptive">${rows.map((x) => `<li><a class="rcard" href="#/requests/${x.ref}">
        <span class="who">${esc(x.name)}</span>${chip(x.status)}
        <span class="meta"><span>${esc(x.service)}</span><span>${esc(x.received)}</span><span>${x.ref}</span></span>${flag(x)}</a></li>`).join('')}</ul>
      <table class="rtable"><caption class="sr-only">Quote requests</caption>
        <thead><tr><th scope="col">Customer</th><th scope="col">Service</th><th scope="col">Received</th><th scope="col">Status</th><th scope="col">Email to you</th><th scope="col"><span class="sr-only">Open</span></th></tr></thead>
        <tbody>${rows.map((x) => `<tr data-href="#/requests/${x.ref}">
          <td><a class="rowlink" href="#/requests/${x.ref}"><span class="who">${esc(x.name)}</span></a><div class="tiny muted">${x.ref}${x.followUp === 'Today' ? ' · <b style="color:var(--warn)">Follow up today</b>' : ''}</div></td>
          <td>${esc(x.service)}<div class="tiny muted">${esc(x.property)} · ${esc(x.freq)}</div></td>
          <td>${esc(x.received)}</td><td>${chip(x.status)}</td><td>${nchip(x.notif)}</td><td>${I('right', '').replace('<svg', '<svg width="18" height="18"')}</td></tr>`).join('')}</tbody></table>`;
  }
  function viewRequests() {
    const f = S.filter;
    const all = ['All', ...LIFECYCLE, 'Cancelled'];
    const cnt = (s) => (s === 'All' ? S.quotes.length : S.quotes.filter((x) => x.status === s).length);
    return shell('requests', 'Quote requests', `
      ${head('Quote requests', 'Everyone who asked for a quote through the website. Newest first.', `<span class="sample" style="align-self:center">Sample data</span>`)}
      <div class="toolbar">
        <div class="search">${I('search')}<label class="sr-only" for="q">Search requests</label><input id="q" type="search" placeholder="Search name, email, phone or MB- number" value="${esc(f.q)}" autocomplete="off" /></div>
        <label class="sr-only" for="svc">Service</label><select id="svc" class="sel">${['All', ...SERVICES].map((s) => `<option ${s === f.service ? 'selected' : ''} value="${s}">${s === 'All' ? 'All services' : s}</option>`).join('')}</select>
        <label class="sr-only" for="rng">Date</label><select id="rng" class="sel">${['Any time', 'Last 7 days', 'Last 30 days'].map((s) => `<option ${s === f.range ? 'selected' : ''}>${s}</option>`).join('')}</select>
      </div>
      <div class="pills" role="group" aria-label="Filter by status">${all.map((s) => `<button type="button" data-act="fstatus" data-v="${s}" aria-pressed="${s === f.status}">${s === 'All' ? 'All' : s}<span class="c">${cnt(s)}</span></button>`).join('')}</div>
      <p class="sr-only" aria-live="polite" id="rcount">${filtered().length} requests shown</p>
      <div id="rows" style="margin-top:8px">${requestRows()}</div>`);
  }

  // ------------------------------------------------------------------ 4. quote request detail
  function viewRequest(ref) {
    const x = S.quotes.find((r) => r.ref === ref);
    if (!x) return shell('requests', 'Not found', `<div class="empty"><h3>That request wasn't found</h3><a class="btn sm" href="#/requests" style="margin-top:12px">Back to requests</a></div>`);
    const idx = LIFECYCLE.indexOf(x.status);
    const contact = `
      <div class="contact-bar" aria-label="Contact ${esc(x.name)}">
        <a href="tel:${(x.phone || '').replace(/\D/g, '')}" data-contact="Call ${esc(x.phone || '')}" ${x.phone ? '' : 'aria-disabled="true"'}>${I('phone')}Call</a>
        <a href="sms:${(x.phone || '').replace(/\D/g, '')}" data-contact="Text ${esc(x.phone || '')}" ${x.phone ? '' : 'aria-disabled="true"'}>${I('text')}Text</a>
        <a href="mailto:${esc(x.email || '')}?subject=${encodeURIComponent('Your Mop Boss quote (' + x.ref + ')')}" data-contact="Email ${esc(x.email || '')}" ${x.email ? '' : 'aria-disabled="true"'}>${I('mail')}Email</a>
      </div>`;
    const steps = `
      <div class="steps" role="group" aria-label="Status">${LIFECYCLE.map((s, i) => {
        const st = x.status === 'Cancelled' ? '' : i < idx ? 'done' : i === idx ? 'now' : '';
        return `<button type="button" class="${st}" data-act="ask-status" data-ref="${x.ref}" data-v="${s}" ${i === idx ? 'aria-current="step"' : ''} aria-label="${s}${st === 'done' ? ' (done)' : st === 'now' ? ' (current)' : ''}"><span class="pip">${st === 'done' ? I('check') : ''}</span>${s}</button>`;
      }).join('')}</div>`;
    const notifCard = `
      <section class="card pad" aria-labelledby="nh">
        <div class="card-head"><h3 id="nh">Email to you</h3>${nchip(x.notif)}</div>
        ${x.notif === 'Delivered' ? `<p class="small">This request reached your inbox ${esc(x.notifAt || '')}.</p>` : ''}
        ${x.notif === 'Waiting' ? `<p class="small">Sending ${esc(x.notifNext)}. Nothing to do.</p>` : ''}
        ${x.notif === 'Handled' ? `<p class="small">Marked as handled another way: ${esc(x.handledHow)}.</p>` : ''}
        ${x.notif === 'Failed' ? `<div class="why small">${esc(x.failReason)}</div><p class="tiny muted" style="margin:8px 0 12px">Tried ${x.attempts} times over about an hour. The request itself is safe here.</p>
          <div class="row wrap"><button class="btn sm primary" data-act="retry" data-ref="${x.ref}">${I('refresh')}Try sending again</button><button class="btn sm" data-act="ask-handled" data-ref="${x.ref}">I handled it another way</button></div>` : ''}
      </section>`;
    const tl = x.activity.map((a) => `<li class="${a.k === 'note' ? 'note' : a.k === 'status' ? 'status' : ''}"><div class="when">${esc(a.t)} ${a.k === 'note' ? `· <span class="private">${I('lock')}Private</span>` : ''}</div><div class="what">${esc(a.w)}</div>${a.body ? `<div class="body">${esc(a.body)}</div>` : ''}</li>`).join('');
    return shell('requests', `Request ${x.ref}`, `
      <a class="back" href="#/requests">${I('left')}All requests</a>
      <div class="page-head" style="margin-bottom:14px"><div class="titles"><div class="row wrap"><h1>${esc(x.name)}</h1>${chip(x.status)}</div><p>${x.ref} · ${esc(x.received)} · <span class="sample">Sample data</span></p></div></div>
      <div class="grid g-main">
        <div class="stack" style="--gap:14px">
          ${contact}
          <section class="card pad" aria-labelledby="sh">
            <div class="card-head"><h3 id="sh">Where this request stands</h3>${x.status !== 'Cancelled' ? `<button class="link-btn small" data-act="ask-status" data-ref="${x.ref}" data-v="Cancelled">Cancel request</button>` : ''}</div>
            ${x.status === 'Cancelled' ? `<div class="notice info">${I('x')}<span>Cancelled: ${esc(x.cancelReason || 'no reason given')}. <button class="link-btn" data-act="ask-status" data-ref="${x.ref}" data-v="New">Reopen</button></span></div>` : steps}
            <p class="small muted">${STATUS_HELP[x.status]}${x.when ? ` · <b style="color:var(--ink)">${esc(x.when)}</b>` : ''}</p>
          </section>
          <section class="card pad" aria-labelledby="dh">
            <div class="card-head"><h3 id="dh">What they asked for</h3></div>
            <dl class="dl">
              <div><dt>Service</dt><dd>${esc(x.service)}</dd></div>
              <div><dt>Home</dt><dd>${esc(x.property)} · ${x.beds} bed · ${x.baths} bath · ${esc(x.size)} sq ft</dd></div>
              <div><dt>How often</dt><dd>${esc(x.freq)}</dd></div>
              <div><dt>ZIP code</dt><dd>${esc(x.zip)}</dd></div>
              <div><dt>Phone</dt><dd>${esc(x.phone || 'Not given')}</dd></div>
              <div><dt>Email</dt><dd>${esc(x.email || 'Not given')}</dd></div>
              <div><dt>Their message</dt><dd style="font-weight:400">${esc(x.message || 'No message')}</dd></div>
            </dl>
          </section>
          <section class="card pad" aria-labelledby="th">
            <div class="card-head"><h3 id="th">History</h3><span class="private">${I('lock')}Only you can see this</span></div>
            <ol class="timeline" id="tl">${tl || '<li><div class="what muted">Nothing yet</div></li>'}</ol>
          </section>
        </div>
        <div class="stack" style="--gap:14px">
          ${x.notif === 'Failed' ? notifCard : ''}
          <section class="card pad" aria-labelledby="ph">
            <div class="card-head"><h3 id="ph">Your price</h3></div>
            <div class="field"><label for="price">Price you quoted</label><div class="money"><span>$</span><input class="input" id="price" inputmode="decimal" value="${esc(x.price || '')}" placeholder="0" /></div>
            <span class="hint">Private. Customers never see this here.</span></div>
            <button class="btn sm" style="margin-top:10px" data-act="save-price" data-ref="${x.ref}">Save price</button>
          </section>
          <section class="card pad" aria-labelledby="fh">
            <div class="card-head"><h3 id="fh">Log a follow-up</h3></div>
            <div class="field"><label for="fhow">How</label><select class="input" id="fhow"><option>Called</option><option>Texted</option><option>Emailed</option><option>Visited</option></select></div>
            <div class="field"><label for="fout">What happened</label><select class="input" id="fout"><option>Spoke with them</option><option>Left a voicemail</option><option>No answer</option><option>Sent a price</option><option>They're thinking it over</option></select></div>
            <div class="field"><label for="fnext">Remind me to follow up</label><select class="input" id="fnext"><option>No reminder</option><option>Tomorrow</option><option>In 3 days</option><option>Next week</option></select></div>
            <button class="btn sm" style="margin-top:12px" data-act="add-follow" data-ref="${x.ref}">Log follow-up</button>
          </section>
          <section class="card pad" aria-labelledby="noteh">
            <div class="card-head"><h3 id="noteh">Private note</h3></div>
            <div class="field"><label class="sr-only" for="note">Private note</label><textarea class="input" id="note" placeholder="Gate code, pets, preferences… Only you can see notes."></textarea></div>
            <button class="btn sm dark" style="margin-top:10px" data-act="add-note" data-ref="${x.ref}">${I('lock')}Add note</button>
          </section>
          ${x.notif === 'Failed' ? '' : notifCard}
        </div>
      </div>`);
  }

  // ------------------------------------------------------------------ publishing bar (shared)
  function pubbar(scope) {
    const e = S.edit;
    const state = e.dirty ? ['dirty', '<b>Unsaved changes</b> · only on this screen'] : e.draft ? ['draft', '<b>Draft saved</b> · not on the website yet'] : ['', '<b>Live</b> · the website matches what you see'];
    return `<div class="pubbar" role="region" aria-label="Publishing">
      <span class="state"><span class="dot ${state[0]}"></span><span>${state[1]}</span></span>
      <button class="btn sm opt" data-act="history">${I('history')}<span>Versions</span></button>
      ${e.dirty || e.draft ? `<button class="btn sm opt" data-act="discard">Discard</button>` : ''}
      <button class="btn sm opt" data-act="save-draft" ${e.dirty ? '' : 'disabled'}>Save draft</button>
      <button class="icon-btn sm pub-more" data-act="pub-more" aria-label="More: save draft, versions, discard">${I('more')}</button>
      <button class="btn sm" data-act="preview" data-scope="${scope}">${I('eye')}<span>Preview</span></button>
      <button class="btn sm primary" data-act="ask-publish" ${e.dirty || e.draft ? '' : 'disabled'}>Publish</button>
    </div>`;
  }

  // ------------------------------------------------------------------ 5. website content editor
  function fieldHtml(f) {
    const len = (f.value || '').length;
    const counter = f.max ? `<span class="count ${len > f.max ? 'over' : ''}" data-count-for="${f.id}">${len} / ${f.max}</span>` : '';
    if (f.type === 'rich')
      return `<div class="field"><span class="label" id="l-${f.id}">${f.label}</span>
        <div class="rte"><div class="bar" role="toolbar" aria-label="Formatting"><button type="button" data-act="fmt" data-cmd="bold" aria-label="Bold"><b>B</b></button><button type="button" data-act="fmt" data-cmd="italic" aria-label="Italic"><i>I</i></button><button type="button" data-act="fmt" data-cmd="link" aria-label="Add link">${I('ext', '').replace('<svg', '<svg width="16" height="16"')}</button><span class="note">Bold, italic and links only</span></div>
        <div contenteditable="true" role="textbox" aria-multiline="true" aria-labelledby="l-${f.id}" data-field="${f.id}" data-ph="${esc(f.ph || '')}">${esc(f.value)}</div></div>
        ${f.ph && !f.value ? `<span class="hint">${esc(f.ph)}</span>` : ''}${counter}</div>`;
    const input = f.type === 'area'
      ? `<textarea class="input" id="f-${f.id}" data-field="${f.id}" placeholder="${esc(f.ph || '')}">${esc(f.value)}</textarea>`
      : `<input class="input" id="f-${f.id}" data-field="${f.id}" value="${esc(f.value)}" placeholder="${esc(f.ph || '')}" />`;
    return `<div class="field"><label for="f-${f.id}">${f.label}</label>${input}<div class="row between"><span class="hint">${esc(f.hint || '')}</span>${counter}</div></div>`;
  }
  function viewWebsite(pageKey) {
    S.page = CONTENT[pageKey] ? pageKey : 'home';
    const page = CONTENT[S.page];
    if (!page.sections.find((s) => s.id === S.section)) S.section = page.sections[0].id;
    const sec = page.sections.find((s) => s.id === S.section);
    let body = (sec.fields || []).map(fieldHtml).join('');
    if (sec.photo)
      body += `<div class="field"><span class="label">Photo</span><div class="row"><img src="${BADGE}" alt="" class="thumb" style="object-fit:cover;border:1px solid var(--line)" /><div class="grow small">linda-badge.png<div class="tiny muted">From Photos & files</div></div><button class="btn sm" data-act="pick-media">Change</button></div></div>`;
    if (sec.list)
      body += `<div class="field"><span class="label">${sec.fields ? 'Points' : 'Items'}</span>
        ${sec.list.length ? `<ul class="list card" style="box-shadow:none">${sec.list.map((t, i) => `<li class="item"><span class="order"><button class="icon-btn sm" aria-label="Move ${esc(t)} up" ${i === 0 ? 'disabled' : ''}>${I('up')}</button><button class="icon-btn sm" aria-label="Move ${esc(t)} down" ${i === sec.list.length - 1 ? 'disabled' : ''}>${I('down')}</button></span><span class="grow name">${esc(t)}</span><button class="btn sm" data-act="edit-item">Edit</button></li>`).join('')}</ul>`
          : `<div class="empty" style="padding:24px">${I('plus')}<p class="small">${esc(sec.empty || 'Nothing here yet.')}</p></div>`}
        <button class="btn sm" style="justify-self:start" data-act="edit-item">${I('plus')}Add</button></div>`;
    if (sec.featured)
      body += `<div class="field"><span class="label">Show these services on the homepage</span><span class="hint">Pick up to four. Names and descriptions come from Services, so they stay the same everywhere.</span>
        <div class="stack" style="--gap:8px;margin-top:6px">${S.services.map((s, i) => `<label class="check"><input type="checkbox" data-field="feat-${s.id}" ${i < 4 ? 'checked' : ''} /> <span><b style="color:var(--ink)">${esc(s.name)}</b><br><span class="small muted">${esc(s.summary)}</span></span></label>`).join('')}</div></div>`;
    return shell('website', 'Website pages', `
      ${head('Website pages', 'Change the words and photos on your website. Nothing goes live until you press Publish.',
        `<div class="pills" role="tablist" aria-label="Page">${Object.entries(CONTENT).map(([k, p]) => `<button role="tab" aria-selected="${k === S.page}" aria-pressed="${k === S.page}" data-act="page" data-v="${k}">${p.label}</button>`).join('')}</div>`)}
      <div class="editor">
        <nav class="card" aria-label="Sections"><ul class="sections">${page.sections.map((s) => `<li><button data-act="section" data-v="${s.id}" ${s.id === S.section ? 'aria-current="true"' : ''}>${esc(s.label)}${S.edit.dirty && s.id === S.section ? '<span class="edited" title="Edited"></span>' : ''}</button></li>`).join('')}</ul></nav>
        <section class="card pad" aria-labelledby="sec-h">
          <div class="card-head"><h2 id="sec-h">${esc(sec.label)}</h2><button class="btn sm ghost" data-act="preview" data-scope="${S.page}">${I('eye')}Preview</button></div>
          <div id="fields">${body}</div>
        </section>
      </div>
      ${pubbar(S.page)}`);
  }

  // ------------------------------------------------------------------ 6. services
  function viewServices() {
    return shell('services', 'Services', `
      ${head('Services', 'What you offer, in the order customers see it. The quote form uses the same list.', `<button class="btn primary" data-act="svc-edit" data-id="new">${I('plus')}Add a service</button>`)}
      <div class="notice info" style="margin-bottom:14px">${I('shield')}<span>Renaming a service never changes past requests. Each request keeps the name the customer picked. A service that has been requested can be hidden but not deleted.</span></div>
      <ul class="list card">${S.services.map((s, i) => `
        <li class="item ${s.web ? '' : 'off'}">
          <span class="order"><button class="icon-btn sm" data-act="svc-move" data-id="${s.id}" data-dir="-1" aria-label="Move ${esc(s.name)} up" ${i === 0 ? 'disabled' : ''}>${I('up')}</button><button class="icon-btn sm" data-act="svc-move" data-id="${s.id}" data-dir="1" aria-label="Move ${esc(s.name)} down" ${i === S.services.length - 1 ? 'disabled' : ''}>${I('down')}</button></span>
          <div class="ph thumb" aria-hidden="true">photo</div>
          <div class="grow" style="min-width:180px"><div class="name">${esc(s.name)}</div><div class="small muted">${esc(s.summary)}</div>
            <div class="tiny muted" style="margin-top:4px">${s.price ? `From $${esc(s.price)}` : 'No price shown'} · ${s.inclusions.length ? `${s.inclusions.length} things included` : '<b style="color:var(--warn)">Add what\'s included</b>'} · requested ${s.used} times <span class="sample">Sample</span></div></div>
          <div class="toggles">${toggle('svc-web', s.id, 'On website', s.web)}${toggle('svc-quote', s.id, 'In quote form', s.quote, !s.web)}</div>
          <button class="btn sm" data-act="svc-edit" data-id="${s.id}">Edit</button>
        </li>`).join('')}</ul>
      ${pubbar('services')}`);
  }
  function serviceSheet(id) {
    const s = id === 'new' ? { id: 'new', name: '', summary: '', price: '', inclusions: [], web: false, quote: false, used: 0 } : S.services.find((x) => x.id === id);
    openSheet(id === 'new' ? 'Add a service' : `Edit ${s.name}`, `
      <div class="field"><label for="sn">Service name</label><input class="input" id="sn" value="${esc(s.name)}" maxlength="40" /><span class="hint">${s.used ? `Past requests keep the name they were made with (${s.used} requests).` : 'Customers see this in the quote form.'}</span></div>
      <div class="field"><label for="ss">Short description</label><textarea class="input" id="ss" maxlength="140">${esc(s.summary)}</textarea></div>
      <div class="field"><span class="label">What's included</span><span class="hint">One item per line. Only list what you always do.</span>
        <div id="incs" class="stack" style="--gap:6px">${s.inclusions.map((t) => incRow(t)).join('')}</div>
        <div class="row"><input class="input" id="incnew" placeholder="e.g. Inside of the microwave" /><button class="btn sm" data-act="inc-add">${I('plus')}Add</button></div></div>
      <div class="field"><label for="sp">Starting price (optional)</label><div class="money"><span>$</span><input class="input" id="sp" inputmode="decimal" value="${esc(s.price)}" placeholder="Leave empty to hide" /></div><span class="hint">Shown as "From $…". Leave empty and the site says "Ask for a quote".</span></div>
      <div class="field"><span class="label">Photo</span><div class="row"><div class="ph thumb">photo</div><button class="btn sm" data-act="pick-media">Choose from Photos & files</button></div></div>`,
      `<button class="btn" data-act="close">Cancel</button><button class="btn primary" data-act="svc-save" data-id="${s.id}">Save to draft</button>`);
  }
  const incRow = (t) => `<div class="row"><span class="grow" style="padding:8px 12px;background:var(--ground);border-radius:10px">${esc(t)}</span><button class="icon-btn sm" data-act="inc-del" aria-label="Remove ${esc(t)}">${I('x')}</button></div>`;

  // ------------------------------------------------------------------ 7. gallery
  function viewGallery() {
    return shell('gallery', 'Gallery', `
      ${head('Gallery', 'Before & after photos of your work. Each pair needs permission and descriptions before it can go live.', `<button class="btn primary" data-act="add-pair">${I('upload')}Add before & after</button>`)}
      <div class="grid g3">${S.gallery.map((g) => {
        const missing = [!g.permission && 'Homeowner permission', (!g.altB || !g.altA) && 'Photo descriptions'].filter(Boolean);
        return `<article class="card gcard">
          <div class="pair"><div class="ph ${g.kind === 'illus' ? 'dark' : ''}"><span class="lbl">Before</span>sample</div><div class="ph after"><span class="lbl">After</span>sample</div></div>
          <div class="body">
            <div class="row wrap"><span class="chip ${g.kind === 'real' ? 'tag-real' : 'tag-illus'}">${g.kind === 'real' ? 'Real result' : 'Illustration'}</span><span class="chip ${g.published ? 'tag-live' : 'tag-off'}">${g.published ? 'On website' : 'Hidden'}</span><span class="sample">Sample</span></div>
            <h3>${esc(g.title)}</h3><p class="small muted">${esc(g.category)}${g.caption ? ' · ' + esc(g.caption) : ''}</p>
            ${missing.length ? `<p class="needs">${I('alert')}Needs: ${missing.join(', ')}</p>` : g.kind === 'real' ? `<p class="perm">${I('check')}Permission recorded</p>` : ''}
          </div>
          <div class="foot">${toggle('g-pub', g.id, 'Show on website', g.published, missing.length > 0)}<span class="grow"></span><button class="btn sm" data-act="g-edit" data-id="${g.id}">Edit</button></div>
        </article>`;
      }).join('')}</div>
      <p class="small muted" style="margin-top:14px">Drag order is the order on the website. Real results and illustrations are always labelled differently, so visitors know what's what.</p>
      ${pubbar('gallery')}`);
  }
  function pairSheet(id) {
    const g = id ? S.gallery.find((x) => x.id === id) : { title: '', category: 'Kitchens', kind: 'real', caption: '', altB: '', altA: '', permission: false };
    openSheet(id ? `Edit "${g.title}"` : 'Add before & after', `
      <div class="grid g2">
        <button class="drop" data-act="fake-upload" style="cursor:pointer">${I('upload')}<b>Before photo</b><span class="tiny muted">Take a photo or choose one</span></button>
        <button class="drop" data-act="fake-upload" style="cursor:pointer">${I('upload')}<b>After photo</b><span class="tiny muted">Same spot, same angle works best</span></button>
      </div>
      <div class="field" style="margin-top:14px"><label for="gt">Title</label><input class="input" id="gt" value="${esc(g.title)}" placeholder="e.g. Kitchen deep clean" /></div>
      <div class="field"><label for="gc">Category</label><select class="input" id="gc">${['Kitchens', 'Bathrooms', 'Living spaces', 'Move-outs', 'Demonstrations'].map((c) => `<option ${c === g.category ? 'selected' : ''}>${c}</option>`).join('')}</select></div>
      <div class="field"><label for="gcap">Caption (optional)</label><input class="input" id="gcap" value="${esc(g.caption)}" placeholder="e.g. Deep Cleaning · March 2026" /></div>
      <div class="field"><label for="gab">Describe the before photo</label><input class="input" id="gab" value="${esc(g.altB)}" /><span class="hint">For people who use screen readers. Say what's in it, e.g. "Stovetop with burnt-on grease".</span></div>
      <div class="field"><label for="gaa">Describe the after photo</label><input class="input" id="gaa" value="${esc(g.altA)}" /></div>
      <fieldset class="field" style="border:0;padding:0;margin-top:14px"><legend class="label" style="margin-bottom:6px">What are these?</legend>
        <div class="radio-cards"><label><input type="radio" name="kind" ${g.kind === 'real' ? 'checked' : ''} /> <span><b>Real photos of my work</b><br><span class="small muted">Labelled "Real result" on the website.</span></span></label>
        <label><input type="radio" name="kind" ${g.kind === 'illus' ? 'checked' : ''} /> <span><b>An illustration or demonstration</b><br><span class="small muted">Labelled "Illustration", never shown as a real job.</span></span></label></div></fieldset>
      <label class="check" style="margin-top:14px"><input type="checkbox" ${g.permission ? 'checked' : ''} /> <span><b>The homeowner said I can show these photos.</b><br><span class="small muted">Required before a real result can go live. No faces, house numbers or personal items.</span></span></label>
      <div class="notice info" style="margin-top:12px">${I('shield')}<span>Photos are resized for fast loading, and hidden location data is removed automatically.</span></div>`,
      `<button class="btn" data-act="close">Cancel</button><button class="btn primary" data-act="g-save">Save to draft</button>`);
  }

  // ------------------------------------------------------------------ 8. media library
  function mediaThumb(m) {
    return m.real ? `<div class="ph" style="background:#fcfcfc"><img src="${m.real}" alt="" style="width:100%;height:100%;object-fit:contain" /></div>` : `<div class="ph ${m.after ? 'after' : ''}">sample photo</div>`;
  }
  function mediaDetails(m) {
    return `<div class="stack" style="--gap:12px">
      <div style="border-radius:16px;overflow:hidden;border:1px solid var(--line)">${mediaThumb(m)}</div>
      <div><b style="color:var(--ink);word-break:break-all">${esc(m.file)}</b><div class="tiny muted">${esc(m.size)} · saved in 4 sizes for fast loading · location data removed ${I('check', '').replace('<svg', '<svg width="12" height="12" style="color:var(--ok);vertical-align:-1px"')}</div></div>
      <div class="field"><label for="malt">Description (alt text)</label><textarea class="input" id="malt" style="min-height:70px" ${m.alt ? '' : 'aria-invalid="true"'}>${esc(m.alt)}</textarea>${m.alt ? '' : `<span class="err">${I('alert')}Add a description before using this photo</span>`}</div>
      <div><span class="label" style="font-weight:600;color:var(--ink)">Where it's used</span>${m.used.length ? `<ul class="small" style="margin:6px 0 0;padding-left:18px">${m.used.map((u) => `<li>${esc(u)}</li>`).join('')}</ul>` : '<p class="small muted">Not used anywhere yet.</p>'}</div>
      <div class="row wrap"><button class="btn sm" data-act="m-replace">${I('refresh')}Replace photo</button>
        <button class="btn sm danger" data-act="m-archive" data-id="${m.id}" ${m.used.length ? 'disabled aria-describedby="arch-why"' : ''}>${I('archive')}Archive</button></div>
      ${m.used.length ? `<p class="tiny muted" id="arch-why">In use, so it can't be archived. Replace it where it's used first.</p>` : ''}
    </div>`;
  }
  function viewMedia() {
    const sel = S.media.find((m) => m.id === S.mediaSel) || S.media[0];
    return shell('media', 'Photos & files', `
      ${head('Photos & files', 'Every photo on your website lives here. Upload once, use anywhere.', `<button class="btn primary" data-act="m-upload">${I('upload')}Upload photos</button>`)}
      <div id="upl"></div>
      <div class="toolbar"><div class="search">${I('search')}<label class="sr-only" for="ms">Search photos</label><input id="ms" type="search" placeholder="Search by name or description" /></div>
        <select class="sel" aria-label="Category"><option>All photos</option><option>Gallery</option><option>Brand</option><option>Services</option><option>Not used</option><option>Archived</option></select></div>
      <div class="grid g-main">
        <div class="mgrid" role="list">${S.media.map((m) => `<button role="listitem" class="mtile" data-act="m-select" data-id="${m.id}" aria-pressed="${m.id === sel.id}">${mediaThumb(m)}<span class="cap"><b>${esc(m.file)}</b><span class="muted">${m.used.length ? `Used in ${m.used.length}` : 'Not used'}${m.alt ? '' : ' · <span style="color:var(--bad);font-weight:600">needs description</span>'}</span></span></button>`).join('')}</div>
        <aside class="card pad" aria-label="Photo details" id="mdet">${mediaDetails(sel)}</aside>
      </div>
      <p class="tiny muted" style="margin-top:14px">Accepted: JPG, PNG, WebP and iPhone photos (HEIC), up to 20 MB each. Other file types can't be uploaded.</p>`);
  }

  // ------------------------------------------------------------------ 9. testimonials
  function viewTestimonials() {
    return shell('testimonials', 'Testimonials', `
      ${head('Testimonials', "Kind words from real customers, shown exactly as they said them.", `<button class="btn primary" data-act="t-add">${I('plus')}Add a testimonial</button>`)}
      <div class="card pad pinked" style="margin-bottom:14px"><div class="row" style="align-items:flex-start">${I('shield', '').replace('<svg', '<svg width="22" height="22" style="color:var(--deep-pink);flex:none"')}<div><b style="color:var(--ink)">Only real words, only with permission.</b><p class="small" style="margin-top:4px">Copy what the customer wrote or said, word for word, and note how they agreed to be quoted. The website never shows star ratings or made-up reviews.</p></div></div></div>
      <ul class="list card">${S.testimonials.map((t, i) => `
        <li class="item quote-card" style="align-items:flex-start">
          <span class="order"><button class="icon-btn sm" aria-label="Move up" ${i === 0 ? 'disabled' : ''}>${I('up')}</button><button class="icon-btn sm" aria-label="Move down" ${i === S.testimonials.length - 1 ? 'disabled' : ''}>${I('down')}</button></span>
          <div class="grow" style="min-width:220px"><blockquote>“${esc(t.quote)}”</blockquote><p class="small" style="margin-top:8px"><b style="color:var(--ink)">${esc(t.name)}</b>${t.area ? `, ${esc(t.area)}` : ''} · ${esc(t.date)} ${t.sample ? '<span class="sample">Sample</span>' : ''}</p>
            <p class="perm" style="margin-top:6px">${I('check')}Permission: ${esc(t.how)}, ${esc(t.when)}</p></div>
          <div class="row wrap">${toggle('t-pub', t.id, 'Show on website', t.published, !!t.sample)}<button class="btn sm" data-act="t-add">Edit</button></div>
        </li>`).join('')}</ul>
      ${S.testimonials.length <= 1 ? `<div class="empty" style="margin-top:14px">${I('star')}<h3>Your first real testimonial goes here</h3><p class="small muted" style="margin-top:6px">Ask a happy customer if you can share what they said. Then add it word for word.</p></div>` : ''}
      ${pubbar('testimonials')}`);
  }
  function testimonialSheet() {
    openSheet('Add a testimonial', `
      <div class="field"><label for="tq">Their words, exactly</label><textarea class="input" id="tq" placeholder="Paste or type exactly what the customer said."></textarea></div>
      <div class="grid g2"><div class="field"><label for="tn">Name to show</label><input class="input" id="tn" placeholder="First name, e.g. Dana" /><span class="hint">First name only, unless they agreed to more.</span></div>
      <div class="field" style="margin-top:0"><label for="ta">Area (optional)</label><input class="input" id="ta" placeholder="e.g. Hyde Park" /></div></div>
      <div class="grid g2"><div class="field"><label for="tw">How they agreed</label><select class="input" id="tw"><option>In writing (email)</option><option>Text message</option><option>Online review they posted</option><option>In person, and I wrote it down</option></select></div>
      <div class="field" style="margin-top:0"><label for="td">Date they agreed</label><input class="input" id="td" type="date" value="2026-11-27" /></div></div>
      <label class="check" style="margin-top:14px"><input type="checkbox" /> <span><b>These are the customer's exact words</b> and they agreed to be quoted on the Mop Boss website.</span></label>`,
      `<button class="btn" data-act="close">Cancel</button><button class="btn primary" data-act="t-save">Save to draft</button>`);
  }

  // ------------------------------------------------------------------ 10. business info & announcements
  function viewSettings() {
    const tabs = `<div class="pills" role="tablist" aria-label="Settings">${[['business', 'Business info'], ['ann', 'Announcements']].map(([k, l]) => `<button role="tab" aria-selected="${S.settingsTab === k}" aria-pressed="${S.settingsTab === k}" data-act="stab" data-v="${k}">${l}</button>`).join('')}</div>`;
    if (S.settingsTab === 'ann') return shell('settings', 'Announcements', `
      ${head('Announcements', 'A short banner across the top of your website, for a set time.', tabs)}
      <div class="row" style="margin-bottom:12px"><button class="btn primary" data-act="ann-new">${I('plus')}New announcement</button></div>
      <ul class="list card">${S.announcements.map((a) => `<li class="item"><span class="grow" style="min-width:200px"><b style="color:var(--ink)">${esc(a.text)}</b><div class="tiny muted">${esc(a.start)} to ${esc(a.end)} · links to ${esc(a.link)} ${a.sample ? '<span class="sample">Sample</span>' : ''}</div></span>
        <span class="chip ${a.state === 'Live' ? 'tag-live' : a.state === 'Scheduled' ? 'nt-wait' : 'tag-off'}">${a.state}</span><button class="btn sm" data-act="ann-new">Edit</button></li>`).join('')}</ul>
      <p class="small muted" style="margin-top:12px">Announcements start and stop on their own. Only one shows at a time.</p>`);
    const days = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
    return shell('settings', 'Business info', `
      ${head('Business info', 'Shown in the footer, contact sections and search results. Leave anything empty that you don\'t want to share.', tabs)}
      <div class="grid g2" style="align-items:start">
        <section class="card pad" aria-labelledby="c-h"><div class="card-head"><h2 id="c-h">Contact</h2></div>
          <div class="field"><label for="bn">Business name</label><input class="input" id="bn" value="Mop Boss" /></div>
          <div class="field"><label for="bp">Business phone</label><input class="input" id="bp" type="tel" value="(513) 319-4988" /><span class="hint">Confirmed. Used for every "Call" button.</span></div>
          <div class="field"><label for="be">Public email</label><input class="input" id="be" type="email" placeholder="Not set yet" /><span class="hint">Customers can write to this. Leave empty to hide email links.</span></div>
          <div class="field"><label for="br">How quickly you reply to quotes</label><select class="input" id="br"><option>Don't say</option><option>Same day</option><option>Within 1 business day</option><option>Within 2 business days</option></select><span class="hint">Shown on the quote confirmation. Only promise what you can keep.</span></div>
        </section>
        <section class="card pad" aria-labelledby="h-h"><div class="card-head"><h2 id="h-h">Hours</h2><span class="tiny muted">Not set yet</span></div>
          <div class="stack" style="--gap:6px">${days.map((d) => `<div class="row wrap" style="gap:8px"><span style="width:96px;font-weight:500;color:var(--ink)">${d}</span>${toggle('noop', d, 'Open', false)}<span class="tiny muted">Closed</span></div>`).join('')}</div>
          <label class="check" style="margin-top:10px"><input type="checkbox" checked /> Don't show hours on the website yet</label>
        </section>
        <section class="card pad" aria-labelledby="a-h"><div class="card-head"><h2 id="a-h">Where you work</h2></div>
          <div class="field"><label for="sa">Areas you serve</label><div class="row"><input class="input" id="sa" placeholder="Type a town or ZIP and press Add" /><button class="btn sm">Add</button></div><span class="hint">None yet. Shown on the website and in search results.</span></div>
          <fieldset class="field" style="border:0;padding:0;margin-top:14px"><legend class="label" style="margin-bottom:6px">Business address on the website</legend>
            <div class="radio-cards"><label><input type="radio" name="addr" checked /> <span><b>Don't show an address</b><br><span class="small muted">Best if you work from home.</span></span></label>
            <label><input type="radio" name="addr" /> <span><b>City and state only</b></span></label>
            <label><input type="radio" name="addr" /> <span><b>Full street address</b><br><span class="small muted">Only for a public office.</span></span></label></div></fieldset>
        </section>
        <section class="card pad" aria-labelledby="t-h"><div class="card-head"><h2 id="t-h">Trust & policies</h2></div>
          <div class="field"><span class="label">Credentials</span><div class="empty" style="padding:16px"><p class="small muted">Add only what you hold, e.g. "Insured". Each can show a badge.</p><button class="btn sm" style="margin-top:8px">${I('plus')}Add credential</button></div></div>
          <div class="field"><label for="pol">Satisfaction policy</label><textarea class="input" id="pol" placeholder="Not set yet. Describe what you do if a customer isn't happy."></textarea></div>
        </section>
        <section class="card pad" aria-labelledby="s-h"><div class="card-head"><h2 id="s-h">Social links</h2></div>
          ${['Facebook', 'Instagram', 'Google Business Profile', 'Nextdoor'].map((s) => `<div class="field"><label for="so-${s[0]}">${s}</label><input class="input" id="so-${s[0]}" placeholder="https://" inputmode="url" /></div>`).join('')}
          <span class="hint">Only web addresses starting with https:// are accepted.</span>
        </section>
        <section class="card pad" aria-labelledby="n-h"><div class="card-head"><h2 id="n-h">Where new requests are emailed</h2></div>
          <p class="small">l•••@e•••.com <span class="sample">Sample</span></p>
          <p class="tiny muted" style="margin-top:6px">Every new request and every "Try sending again" goes only here. Changing it asks for your password and a confirmation email.</p>
          <button class="btn sm" style="margin-top:10px" data-act="change-alert">Change address</button>
        </section>
      </div>
      ${pubbar('settings')}`);
  }
  function annSheet() {
    openSheet('Announcement', `
      <div class="field"><label for="at">Message</label><input class="input" id="at" maxlength="120" value="Holiday bookings are open. Ask about December dates." /><span class="count">51 / 120</span></div>
      <div class="field"><label for="al">Button links to</label><select class="input" id="al"><option>Quote page</option><option>Services page</option><option>No link</option></select><span class="hint">Links stay inside your website.</span></div>
      <div class="grid g2"><div class="field"><label for="as">Starts</label><input class="input" id="as" type="date" value="2026-12-01" /></div><div class="field" style="margin-top:0"><label for="ae">Ends</label><input class="input" id="ae" type="date" value="2026-12-24" /><span class="hint">Required, so nothing stays up by accident.</span></div></div>
      <div class="field"><span class="label">Preview</span><div class="pv-banner" style="border-radius:10px"><b>✦</b> Holiday bookings are open. Ask about December dates. <u>Get a quote</u></div></div>`,
      `<button class="btn" data-act="close">Cancel</button><button class="btn primary" data-act="ann-save">Schedule it</button>`);
  }

  // ------------------------------------------------------------------ 11. notification center
  function viewNotifications() {
    const groups = {
      attention: S.quotes.filter((x) => x.notif === 'Failed'),
      waiting: S.quotes.filter((x) => x.notif === 'Waiting'),
      delivered: S.quotes.filter((x) => x.notif === 'Delivered'),
      handled: S.quotes.filter((x) => x.notif === 'Handled'),
    };
    const labels = { attention: 'Needs you', waiting: 'Sending soon', delivered: 'Emailed', handled: 'Handled another way' };
    const list = groups[S.ntab];
    const card = (x) => `<article class="ncard ${x.notif === 'Failed' ? 'attention' : ''}">
      <div class="row wrap"><b style="color:var(--ink);font-size:15.5px">${esc(x.name)}</b>${nchip(x.notif)}<span class="grow"></span><span class="tiny muted">${x.ref} · ${esc(x.received)}</span></div>
      ${x.notif === 'Failed' ? `<div class="why">${esc(x.failReason)}</div><p class="tiny muted">Tried ${x.attempts} times over about an hour. The request is saved and you can reply to the customer now.</p>
        <div class="row wrap"><button class="btn sm primary" data-act="retry" data-ref="${x.ref}">${I('refresh')}Try sending again</button><button class="btn sm" data-act="ask-handled" data-ref="${x.ref}">I handled it another way</button><a class="btn sm ghost" href="#/requests/${x.ref}">Open request</a></div>` : ''}
      ${x.notif === 'Waiting' ? `<p class="small">Sending ${esc(x.notifNext)}. No action needed.</p>` : ''}
      ${x.notif === 'Delivered' ? `<p class="small muted">Reached your inbox${x.notifAt ? ' ' + esc(x.notifAt) : ''}.</p>` : ''}
      ${x.notif === 'Handled' ? `<p class="small muted">${esc(x.handledHow)}</p>` : ''}
    </article>`;
    return shell('notifications', 'Request alerts', `
      ${head('Request alerts', 'Every new request is saved first, then emailed to you. This shows whether each email got through.', '<span class="sample" style="align-self:center">Sample data</span>')}
      <div class="card pad" style="margin-bottom:14px"><div class="explain">
        <div>${I('inbox', '').replace('<svg', '<svg width="20" height="20" style="color:var(--deep-pink);flex:none"')}<span><b style="color:var(--ink)">Saved</b><br>The request is safe the moment it's sent.</span></div>
        <div>${I('clock', '').replace('<svg', '<svg width="20" height="20" style="color:var(--info);flex:none"')}<span><b style="color:var(--ink)">Sending soon</b><br>If email is slow, we keep trying for about an hour.</span></div>
        <div>${I('check', '').replace('<svg', '<svg width="20" height="20" style="color:var(--ok);flex:none"')}<span><b style="color:var(--ink)">Emailed</b><br>It reached your inbox.</span></div>
        <div>${I('alert', '').replace('<svg', '<svg width="20" height="20" style="color:var(--bad);flex:none"')}<span><b style="color:var(--ink)">Needs you</b><br>Email didn't work. Reply from here, then fix or mark it.</span></div>
      </div></div>
      <div class="ntabs" role="tablist" aria-label="Alert status">${Object.keys(groups).map((k) => `<button role="tab" aria-selected="${S.ntab === k}" data-act="ntab" data-v="${k}">${labels[k]}<span class="badge" style="${k === 'attention' && groups[k].length ? '' : 'background:#eeeef0'}">${groups[k].length}</span></button>`).join('')}</div>
      <div class="stack" style="--gap:10px" role="tabpanel">${list.length ? list.map(card).join('') : `<div class="empty">${I('check')}<h3>All clear</h3><p class="small muted">Nothing here right now.</p></div>`}</div>
      <p class="tiny muted" style="margin-top:14px">"Try sending again" only ever emails your request-alert address (Business info). It can't send to anyone else.</p>`);
  }

  // ------------------------------------------------------------------ 12. account & security
  function viewAccount() {
    return shell('account', 'Account & security', `
      ${head('Account & security', 'Keep your Command Center locked to you.')}
      <div class="grid g2" style="align-items:start">
        <section class="card pad" aria-labelledby="pr-h"><div class="card-head"><h2 id="pr-h">Your details</h2></div>
          <div class="row" style="margin-bottom:12px">${avatar()}<div><b style="color:var(--ink)">Linda Tucker</b><div class="tiny muted">Owner · full access</div></div></div>
          <div class="field"><label for="ae1">Sign-in email</label><input class="input" id="ae1" type="email" value="linda@example.com" /><span class="hint">Changing it sends a confirmation to both addresses. <span class="sample">Sample</span></span></div>
        </section>
        <section class="card pad" aria-labelledby="pw-h"><div class="card-head"><h2 id="pw-h">Password</h2></div>
          <div class="field"><label for="cp">Current password</label><input class="input" id="cp" type="password" autocomplete="current-password" /></div>
          <div class="field"><label for="np">New password</label><input class="input" id="np" type="password" autocomplete="new-password" /><span class="hint">At least 12 characters. A short sentence works well.</span></div>
          <button class="btn sm" style="margin-top:12px" data-act="pw-change">Change password</button>
          <p class="tiny muted" style="margin-top:8px">Changing your password signs out your other devices.</p>
        </section>
        <section class="card pad" aria-labelledby="tf-h"><div class="card-head"><h2 id="tf-h">Two-step sign-in</h2><span class="chip tag-live">${I('check')}On</span></div>
          <p class="small">After your password, you enter a code from your authenticator app. Even someone with your password can't get in.</p>
          <div class="row wrap" style="margin-top:12px"><button class="btn sm" data-act="tfa">Set up on a new phone</button><button class="btn sm" data-act="codes">${I('key')}Recovery codes</button></div>
          <p class="tiny muted" style="margin-top:8px">8 of 10 recovery codes left.</p>
        </section>
        <section class="card pad" aria-labelledby="se-h"><div class="card-head"><h2 id="se-h">Where you're signed in</h2></div>
          <ul class="list" id="sess">${S.sessions.map((s) => `<li class="item" style="padding:10px 0">${I('device', '').replace('<svg', '<svg width="22" height="22" style="color:var(--muted)"')}<span class="grow"><b style="color:var(--ink)">${esc(s.what)}</b><div class="tiny muted">${esc(s.where)} · ${esc(s.when)}</div></span>${s.current ? '<span class="chip tag-live">This device</span>' : `<button class="btn sm" data-act="sess-out" data-id="${s.id}">Sign out</button>`}</li>`).join('')}</ul>
          <button class="btn sm danger" style="margin-top:10px" data-act="sess-all">Sign out everywhere else</button>
          <p class="tiny muted" style="margin-top:8px">You're signed out after 30 minutes without activity, and every 12 hours at most.</p>
        </section>
        <section class="card pad" aria-labelledby="tm-h" style="grid-column:1/-1"><div class="card-head"><h2 id="tm-h">People & permissions</h2><span class="chip tag-off">Staff accounts: later</span></div>
          <p class="small">Right now only you have an account. When you hire help, you'll be able to invite staff with limited access. Nobody can sign up on their own.</p>
          <div style="overflow-x:auto;margin-top:12px"><table class="role-table"><caption class="sr-only">What each role can do</caption>
            <thead><tr><th scope="col">Can…</th><th scope="col">Owner (you)</th><th scope="col">Staff (future)</th></tr></thead>
            <tbody>${[['See and update quote requests', 1, 1], ['Add private notes and log follow-ups', 1, 1], ['Edit and publish website content', 1, 0], ['Upload and manage photos', 1, 1], ['Retry or resolve request alerts', 1, 0], ['Change business info and alert address', 1, 0], ['Manage people and security', 1, 0]]
              .map(([l, o, s]) => `<tr><td>${l}</td><td class="${o ? 'yes' : 'no'}">${o ? '✓' : '—'}</td><td class="${s ? 'yes' : 'no'}">${s ? '✓' : '—'}</td></tr>`).join('')}</tbody></table></div>
        </section>
        <section class="card pad" aria-labelledby="ra-h" style="grid-column:1/-1"><div class="card-head"><h2 id="ra-h">Recent security activity</h2><span class="sample">Sample</span></div>
          <ul class="feed">${[['shield', 'Signed in on iPhone · Safari', 'Today, 6:58 AM'], ['key', 'Used two-step code', 'Today, 6:58 AM'], ['alert', '3 wrong passwords, then sign-in paused for 15 minutes', 'Nov 22, 11:04 PM'], ['lock', 'Password changed', 'Nov 15, 10:01 AM']]
            .map(([i, w, t]) => `<li><span class="dot">${I(i)}</span><div class="grow">${w}<div class="tiny muted">${t}</div></div></li>`).join('')}</ul>
        </section>
      </div>`);
  }

  // ------------------------------------------------------------------ 14. drafts, preview & publishing
  function viewPublishing() {
    return shell('publishing', 'Changes & versions', `
      ${head('Changes & versions', 'Edit, save a draft, preview, then publish. Your website changes within about a minute. No developer needed.')}
      <div class="card pad" style="margin-bottom:14px"><div class="explain">
        ${[['brush', 'Edit', 'Change words or photos. Nothing is public yet.'], ['note', 'Save draft', 'Come back later. Drafts are private.'], ['eye', 'Preview', 'See it exactly as visitors will, on phone and computer.'], ['globe', 'Publish', 'Live within about a minute. Every version is kept.']]
          .map(([i, t, d], n) => `<div><span class="badge" style="flex:none;background:${n === 3 ? 'var(--pink)' : 'var(--ink)'};color:${n === 3 ? 'var(--ink)' : '#fff'}">${n + 1}</span><span><b style="color:var(--ink)">${t}</b><br>${d}</span></div>`).join('')}
      </div></div>
      <div class="grid g-main">
        <section class="card pad" aria-labelledby="wp-h">
          <div class="card-head"><h2 id="wp-h">Waiting to publish</h2><span class="badge">${S.pending.length}</span></div>
          ${S.pending.length ? `<ul class="list">${S.pending.map((p) => `<li class="item" style="padding:12px 0"><span class="chip tag-draft">Draft</span><span class="grow" style="min-width:180px"><b style="color:var(--ink)">${esc(p.area)}</b> · ${esc(p.what)}<div class="tiny muted">${esc(p.when)}</div></span>
            <button class="btn sm" data-act="preview" data-scope="home">${I('eye')}Preview</button><button class="btn sm" data-act="pub-discard" data-id="${p.id}">Discard</button></li>`).join('')}</ul>
            <div class="row wrap" style="margin-top:14px"><button class="btn primary" data-act="pub-all">Publish all ${S.pending.length} changes</button></div>`
            : `<div class="empty">${I('check')}<h3>Everything is live</h3><p class="small muted">Your website matches your latest changes.</p></div>`}
        </section>
        <section class="card pad" aria-labelledby="vh-h">
          <div class="card-head"><h2 id="vh-h">Published versions</h2></div>
          <ol class="timeline">${S.versions.map((v, i) => `<li class="${i === 0 ? 'status' : ''}"><div class="when">${esc(v.when)} · ${esc(v.who)}${i === 0 ? ' · <b style="color:var(--ok)">Live now</b>' : ''}</div><div class="what">${esc(v.what)}</div>${i ? `<div class="row" style="margin-top:6px"><button class="btn sm" data-act="v-view">View</button><button class="btn sm" data-act="v-restore" data-id="${v.id}">Restore</button></div>` : ''}</li>`).join('')}</ol>
          <p class="tiny muted" style="margin-top:10px">Restoring makes a draft from that version, so you can preview it before it goes live.</p>
        </section>
      </div>`);
  }

  // ------------------------------------------------------------------ preview modal (public look)
  function previewHtml(scope, phone) {
    const get = (id) => {
      const el = document.querySelector(`[data-field="${id}"]`);
      if (el) return el.isContentEditable ? el.textContent : el.value;
      for (const p of Object.values(CONTENT)) for (const s of p.sections) for (const f of s.fields || []) if (f.id === id) return f.value;
      return '';
    };
    const accent = get('h2').split(' ');
    const banner = S.announcements.find((a) => a.state === 'Live');
    if (scope === 'about')
      return `<div class="pv ${phone ? 'phone' : ''}"><div class="pv-nav"><img src="${LOGO}" alt="" /><span>Get a quote</span></div>
        <div class="pv-hero"><div class="eb">Meet the boss</div><h3>Linda <em>Tucker</em></h3><p>${esc(get('bio')) || '<i class="muted">Your story will appear here once you write it. Until then, this section stays hidden on the live site.</i>'}</p></div></div>`;
    return `<div class="pv ${phone ? 'phone' : ''}">${banner ? `<div class="pv-banner"><b>✦</b> ${esc(banner.text)}</div>` : ''}
      <div class="pv-nav"><img src="${LOGO}" alt="" /><span>Get a quote</span></div>
      <div class="pv-hero"><div class="eb">Expert housekeeping</div><h3>${esc(get('h1'))}<br><em>${esc(accent.slice(0, 2).join(' '))}</em> ${esc(accent.slice(2).join(' '))}</h3>
        <p>${esc(phone ? get('leadM') : get('lead'))}</p><span class="cta">${esc(get('cta'))}</span></div></div>`;
  }
  function openPreview(scope) {
    const draw = (phone) => `<div class="row wrap" style="margin-bottom:12px"><div class="pills" role="group" aria-label="Preview size"><button data-act="pv-size" data-v="desk" aria-pressed="${!phone}">Computer</button><button data-act="pv-size" data-v="phone" aria-pressed="${phone}">Phone</button></div><span class="grow"></span><span class="chip tag-draft">Preview · not public</span></div>
      <div class="pv-wrap" id="pvw" data-scope="${scope}">${previewHtml(scope, phone)}</div>
      <p class="tiny muted" style="margin-top:10px">This preview uses the real website design. Only you can see it.</p>`;
    openSheet('Preview', `<div id="pvbody">${draw(false)}</div>`, `<button class="btn" data-act="close">Keep editing</button><button class="btn primary" data-act="ask-publish">Publish</button>`, true);
    S._drawPreview = draw;
  }

  // ------------------------------------------------------------------ sheets & toasts
  let lastFocus = null;
  function openSheet(title, body, foot = '', wide = false) {
    closeSheet(true);
    lastFocus = document.activeElement;
    const host = S.device === 'phone' ? $('#frame') : document.body;
    const o = document.createElement('div');
    o.className = 'overlay';
    o.innerHTML = `<div class="sheet ${wide ? 'wide' : ''}" role="dialog" aria-modal="true" aria-labelledby="sheet-t"><div class="grabber"></div>
      <div class="sheet-head"><h2 id="sheet-t">${title}</h2><button class="icon-btn sm" data-act="close" aria-label="Close">${I('x')}</button></div>
      <div class="sheet-body">${body}</div>${foot ? `<div class="sheet-foot">${foot}</div>` : ''}</div>`;
    o.addEventListener('click', (e) => { if (e.target === o) closeSheet(); });
    host.appendChild(o);
    (o.querySelector('input,textarea,select,[contenteditable]') || o.querySelector('[data-act="close"]')).focus();
  }
  function closeSheet(silent) {
    $$('.overlay').forEach((o) => o.remove());
    if (!silent && lastFocus && document.contains(lastFocus)) lastFocus.focus();
  }
  function toast(msg, icon = 'check') {
    const t = document.createElement('div');
    t.className = 'toast';
    t.innerHTML = `${I(icon)}<span>${msg}</span>`;
    $('#toasts').appendChild(t);
    setTimeout(() => t.remove(), 3600);
  }
  function moreMenu() {
    const items = navItems().flatMap((g) => g.items);
    openSheet('Menu', `<nav aria-label="All sections"><ul class="list">${items.map((n) => `<li><a class="item" href="${n.href}" data-act="close-nav" style="text-decoration:none;color:var(--ink);font-weight:500">${I(n.icon, '').replace('<svg', '<svg width="22" height="22" style="color:var(--deep-pink)"')}<span class="grow">${n.label}</span>${n.badge ? `<span class="badge">${n.badge}</span>` : ''}</a></li>`).join('')}
      <li><button class="item" data-act="logout" style="width:100%;border:0;background:none;cursor:pointer;color:var(--ink);font-weight:500">${I('logout', '').replace('<svg', '<svg width="22" height="22" style="color:var(--deep-pink)"')}<span class="grow" style="text-align:left">Sign out</span></button></li></ul></nav>`);
  }

  // ------------------------------------------------------------------ actions
  const findQ = (ref) => S.quotes.find((x) => x.ref === ref);
  const now = () => 'Just now';
  function logActivity(x, k, w, body) { x.activity.unshift({ t: now(), k, w, body }); }

  const actions = {
    logout: () => { closeSheet(true); location.hash = '#/login'; toast('Signed out. See you soon.', 'logout'); },
    more: (e) => { e.preventDefault(); moreMenu(); },
    'close-nav': () => closeSheet(true),
    close: () => closeSheet(),
    'view-site': (e) => { e.preventDefault(); toast('Opens your public website in a new tab.', 'ext'); },
    'show-pw': (e, el) => { const i = $('#pw'); i.type = i.type === 'password' ? 'text' : 'password'; el.setAttribute('aria-label', i.type === 'password' ? 'Show password' : 'Hide password'); },
    fstatus: (e, el) => { S.filter.status = el.dataset.v; render(); },
    'clear-filters': () => { S.filter = { q: '', status: 'All', service: 'All', range: 'Any time' }; render(); },
    'ask-status': (e, el) => {
      const x = findQ(el.dataset.ref), v = el.dataset.v;
      if (v === x.status) return toast(`Already ${v}.`, 'check');
      const extra = v === 'Quoted' ? `<div class="field" style="margin-top:12px"><label for="sq">Price you quoted (optional)</label><div class="money"><span>$</span><input class="input" id="sq" inputmode="decimal" value="${esc(x.price || '')}" /></div></div>`
        : v === 'Scheduled' ? `<div class="field" style="margin-top:12px"><label for="sd">Date and time</label><input class="input" id="sd" type="datetime-local" value="2026-12-03T09:00" /></div>`
        : v === 'Cancelled' ? `<div class="field" style="margin-top:12px"><label for="sr">Reason (private)</label><select class="input" id="sr"><option>Customer changed their mind</option><option>Found another option</option><option>Outside my area</option><option>Couldn't reach them</option><option>Other</option></select></div>` : '';
      openSheet(`Mark as ${v}?`, `<p>${STATUS_HELP[v]}</p><p class="small muted" style="margin-top:8px">${esc(x.name)} won't be told. This is saved in the history with the time and your name.</p>${extra}`,
        `<button class="btn" data-act="close">Not now</button><button class="btn ${v === 'Cancelled' ? 'danger' : 'primary'}" data-act="set-status" data-ref="${x.ref}" data-v="${v}">Mark as ${v}</button>`);
    },
    'set-status': (e, el) => {
      const x = findQ(el.dataset.ref), v = el.dataset.v, from = x.status;
      const price = $('#sq')?.value.trim(); const when = $('#sd')?.value; const reason = $('#sr')?.value;
      x.status = v;
      if (price) x.price = price;
      if (when) x.when = new Date(when).toLocaleString('en-US', { weekday: 'short', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' });
      if (reason) x.cancelReason = reason;
      if (x.followUp === 'Today' && v !== 'Contacted') delete x.followUp;
      logActivity(x, 'status', `Status changed from ${from} to ${v}${price ? ` · Quoted $${price}` : ''}${reason ? ` · ${reason}` : ''}`);
      closeSheet(true); render(); toast(`Marked as ${v}.`);
    },
    'add-note': (e, el) => {
      const t = $('#note').value.trim(); if (!t) return $('#note').focus();
      const x = findQ(el.dataset.ref); x.notes.push({ t: now(), w: t }); logActivity(x, 'note', 'Private note added', t); render(); toast('Note saved. Only you can see it.', 'lock');
    },
    'save-price': (e, el) => {
      const x = findQ(el.dataset.ref), v = $('#price').value.trim().replace(/[^\d.]/g, '');
      if (!v) return toast('Enter a price first.', 'alert');
      x.price = v; logActivity(x, 'sys', `Price recorded: $${v}`); render(); toast(`Price saved: $${v}.`);
    },
    'add-follow': (e, el) => {
      const x = findQ(el.dataset.ref), how = $('#fhow').value, out = $('#fout').value, next = $('#fnext').value;
      logActivity(x, 'follow', `${how} · ${out}${next !== 'No reminder' ? ` · Follow up ${next.toLowerCase()}` : ''}`);
      if (next !== 'No reminder') x.followUp = next; else delete x.followUp;
      if (x.status === 'New') { logActivity(x, 'status', 'Status changed from New to Contacted'); x.status = 'Contacted'; }
      render(); toast('Follow-up logged.');
    },
    retry: (e, el) => {
      const x = findQ(el.dataset.ref); x.notif = 'Waiting'; x.notifNext = 'now'; logActivity(x, 'sys', 'You asked to send the email again');
      render(); toast('Sending again to your request-alert address…', 'refresh');
      setTimeout(() => { x.notif = 'Delivered'; x.notifAt = 'just now'; logActivity(x, 'sys', 'Request emailed to you'); render(); toast('Delivered to your inbox.'); }, 1800);
    },
    'ask-handled': (e, el) => {
      const x = findQ(el.dataset.ref);
      openSheet('Handled another way?', `<p>Use this when you've already got the request to yourself without email, so it stops asking for attention. It won't be emailed.</p>
        <fieldset class="field" style="border:0;padding:0;margin-top:14px"><legend class="label" style="margin-bottom:6px">How did you handle it?</legend><div class="radio-cards">
        ${['I read it here and contacted the customer', 'The customer phoned me directly', 'Other'].map((t, i) => `<label><input type="radio" name="hh" value="${t}" ${i === 0 ? 'checked' : ''} /> <span>${t}</span></label>`).join('')}</div></fieldset>`,
        `<button class="btn" data-act="close">Cancel</button><button class="btn primary" data-act="set-handled" data-ref="${x.ref}">Mark as handled</button>`);
    },
    'set-handled': (e, el) => {
      const x = findQ(el.dataset.ref); x.notif = 'Handled'; x.handledHow = $('input[name="hh"]:checked').value; logActivity(x, 'sys', `Alert marked as handled: ${x.handledHow}`);
      closeSheet(true); render(); toast('Marked as handled.');
    },
    page: (e, el) => { location.hash = `#/website/${el.dataset.v}`; },
    section: (e, el) => { S.section = el.dataset.v; render(); $('#sec-h')?.focus?.(); },
    'save-draft': () => { S.edit = { dirty: false, draft: true }; render(); toast('Draft saved. It\'s not on your website yet.', 'note'); },
    discard: () => openSheet('Discard changes?', '<p>Your unpublished changes will be removed. The live website stays as it is.</p>', '<button class="btn" data-act="close">Keep them</button><button class="btn danger" data-act="do-discard">Discard changes</button>'),
    'do-discard': () => { Object.assign(CONTENT, clone(PUBLISHED)); S.edit = { dirty: false, draft: false }; closeSheet(true); render(); toast('Changes discarded.'); },
    preview: (e, el) => openPreview(el.dataset.scope || 'home'),
    'pv-size': (e, el) => { const w = $('#pvw'); $('#pvbody').innerHTML = S._drawPreview(el.dataset.v === 'phone').replace(/data-scope="[^"]*"/, `data-scope="${w.dataset.scope}"`); },
    'ask-publish': () => openSheet('Publish to your website?', `<p>Visitors will see these changes within about a minute.</p><ul class="small" style="margin:10px 0 0;padding-left:18px">${S.pending.map((p) => `<li>${esc(p.area)} · ${esc(p.what)}</li>`).join('') || '<li>Your latest edits</li>'}</ul><p class="tiny muted" style="margin-top:10px">The current version is kept, so you can restore it any time.</p>`,
      '<button class="btn" data-act="close">Not yet</button><button class="btn primary" data-act="do-publish">Publish now</button>'),
    'do-publish': () => {
      S.versions.unshift({ id: 'v' + Date.now(), when: 'Just now', what: S.pending.map((p) => `${p.area} · ${p.what}`).join('; ') || 'Website changes', who: 'Linda' });
      S.pending = []; S.edit = { dirty: false, draft: false }; Object.assign(PUBLISHED, clone(CONTENT)); closeSheet(true); render(); toast('Published. Your website updates within a minute.', 'globe');
    },
    'pub-all': () => actions['ask-publish'](),
    'pub-more': () => openSheet('Draft options', `<div class="stack" style="--gap:8px">
      <button class="btn block" data-act="save-draft" ${S.edit.dirty ? '' : 'disabled'}>Save draft</button>
      <button class="btn block" data-act="history">${I('history')}Versions</button>
      ${S.edit.dirty || S.edit.draft ? '<button class="btn block danger" data-act="discard">Discard changes</button>' : ''}</div>`),
    'pub-discard': (e, el) => { S.pending = S.pending.filter((p) => p.id !== el.dataset.id); render(); toast('Draft discarded.'); },
    history: () => openSheet('Versions', `<ol class="timeline">${S.versions.map((v, i) => `<li class="${i === 0 ? 'status' : ''}"><div class="when">${esc(v.when)} · ${esc(v.who)}${i === 0 ? ' · <b style="color:var(--ok)">Live now</b>' : ''}</div><div class="what">${esc(v.what)}</div>${i ? `<button class="btn sm" style="margin-top:6px" data-act="v-restore" data-id="${v.id}">Restore as draft</button>` : ''}</li>`).join('')}</ol>`),
    'v-restore': (e, el) => { const v = S.versions.find((x) => x.id === el.dataset.id); S.pending.unshift({ id: 'p' + Date.now(), area: 'Restored', what: v.what, when: 'Draft from ' + v.when }); S.edit = { dirty: false, draft: true }; closeSheet(true); render(); toast('Restored as a draft. Preview it, then publish.', 'history'); },
    'v-view': () => openPreview('home'),
    fmt: (e, el) => { e.preventDefault(); if (el.dataset.cmd === 'link') toast('Links can point to your own pages, phone or email only.', 'ext'); else document.execCommand(el.dataset.cmd); },
    'edit-item': () => openSheet('Edit item', `<div class="field"><label for="it">Title</label><input class="input" id="it" value="Straight talk." maxlength="40" /></div><div class="field"><label for="ib">Text</label><textarea class="input" id="ib">A clear quote, clear expectations, and a real person on the other end of the phone.</textarea></div>`, '<button class="btn" data-act="close">Cancel</button><button class="btn primary" data-act="mark-dirty-close">Done</button>'),
    'mark-dirty-close': () => { S.edit.dirty = true; closeSheet(true); render(); },
    'pick-media': () => openSheet('Choose a photo', `<div class="mgrid">${S.media.map((m) => `<button class="mtile" data-act="mark-dirty-close">${mediaThumb(m)}<span class="cap"><b>${esc(m.file)}</b></span></button>`).join('')}</div>`, '<button class="btn" data-act="close">Cancel</button>', true),
    'svc-move': (e, el) => { const i = S.services.findIndex((s) => s.id === el.dataset.id), j = i + Number(el.dataset.dir); [S.services[i], S.services[j]] = [S.services[j], S.services[i]]; S.edit.dirty = true; render(); toast('Order changed. Publish when ready.', 'layers'); },
    'svc-edit': (e, el) => serviceSheet(el.dataset.id),
    'inc-add': () => { const v = $('#incnew').value.trim(); if (!v) return; $('#incs').insertAdjacentHTML('beforeend', incRow(v)); $('#incnew').value = ''; $('#incnew').focus(); },
    'inc-del': (e, el) => el.closest('.row').remove(),
    'svc-save': (e, el) => {
      const name = $('#sn').value.trim(); if (!name) return $('#sn').setAttribute('aria-invalid', 'true');
      const data = { name, summary: $('#ss').value.trim(), price: $('#sp').value.trim(), inclusions: $$('#incs .grow').map((n) => n.textContent) };
      if (el.dataset.id === 'new') S.services.push({ id: 'svc_' + Date.now(), web: false, quote: false, used: 0, ...data });
      else Object.assign(S.services.find((s) => s.id === el.dataset.id), data);
      S.pending.unshift({ id: 'p' + Date.now(), area: 'Services', what: `${name} edited`, when: 'Draft saved just now' });
      S.edit = { dirty: false, draft: true }; closeSheet(true); render(); toast('Saved to draft.', 'note');
    },
    'add-pair': (e) => { if (location.hash !== '#/gallery') { e.preventDefault(); location.hash = '#/gallery'; setTimeout(() => pairSheet(), 50); } else pairSheet(); },
    'g-edit': (e, el) => pairSheet(el.dataset.id),
    'g-save': () => { S.pending.unshift({ id: 'p' + Date.now(), area: 'Gallery', what: 'Photo pair updated', when: 'Draft saved just now' }); S.edit = { dirty: false, draft: true }; closeSheet(true); render(); toast('Saved to draft.', 'note'); },
    'fake-upload': (e, el) => { el.innerHTML = `${I('check')}<b>Photo added</b><span class="tiny muted">Resized · location data removed</span>`; },
    'm-select': (e, el) => { S.mediaSel = el.dataset.id; if (S.device === 'phone' || $('#app').offsetWidth < 1000) { const m = S.media.find((x) => x.id === el.dataset.id); openSheet('Photo details', mediaDetails(m)); } render(); },
    'm-upload': () => {
      const box = $('#upl');
      box.innerHTML = `<div class="drop" style="margin-bottom:14px"><b>Uploading kitchen-after-2.heic</b><ul class="progress-steps" id="psteps">
        ${['Checking it is a real photo', 'Removing location data', 'Making fast-loading sizes', 'Saved to Photos & files'].map((t) => `<li>${I('clock')}${t}</li>`).join('')}</ul></div>`;
      $$('#psteps li').forEach((li, i) => setTimeout(() => { li.className = 'done'; li.querySelector('svg').outerHTML = I('check'); if (i === 3) toast('Photo uploaded. Add a description so it can be used.', 'image'); }, 600 * (i + 1)));
      setTimeout(() => { box.insertAdjacentHTML('beforeend', `<div class="notice bad" style="margin-bottom:14px">${I('alert')}<span><b>invoice.pdf</b> wasn't uploaded. Only photos (JPG, PNG, WebP, HEIC) can be added here.</span></div>`); }, 2900);
    },
    'm-replace': () => toast('Choose a new photo. Everywhere it\'s used updates when you publish.', 'refresh'),
    'm-archive': (e, el) => { const m = S.media.find((x) => x.id === el.dataset.id); S.media = S.media.filter((x) => x !== m); S.mediaSel = S.media[0].id; closeSheet(true); render(); toast(`${esc(m.file)} archived. Restore it from "Archived".`, 'archive'); },
    't-add': () => testimonialSheet(),
    't-save': () => { closeSheet(true); toast('Saved to draft. Publish it when you\'re ready.', 'note'); },
    stab: (e, el) => { S.settingsTab = el.dataset.v; render(); },
    'go-ann': (e) => { e.preventDefault(); S.settingsTab = 'ann'; location.hash = '#/settings'; render(); },
    'ann-new': () => annSheet(),
    'ann-save': () => { closeSheet(true); toast('Scheduled. It starts Dec 1 and stops on its own Dec 24.', 'megaphone'); },
    'change-alert': () => openSheet('Change where requests are emailed', `<div class="field"><label for="na">New address</label><input class="input" id="na" type="email" /></div><div class="field"><label for="cpw">Your password</label><input class="input" id="cpw" type="password" autocomplete="current-password" /></div><p class="small muted" style="margin-top:10px">We'll email the new address to confirm it, and tell the old one. Nothing changes until it's confirmed.</p>`, '<button class="btn" data-act="close">Cancel</button><button class="btn primary" data-act="close-toast" data-msg="Check the new inbox to confirm.">Send confirmation</button>'),
    'close-toast': (e, el) => { closeSheet(true); toast(el.dataset.msg, 'mail'); },
    ntab: (e, el) => { S.ntab = el.dataset.v; render(); },
    'pw-change': () => toast('Password changed. Other devices were signed out.', 'lock'),
    tfa: () => openSheet('Set up two-step sign-in', `<ol class="small" style="padding-left:18px;margin:0" class="stack"><li>Open your authenticator app (for example Microsoft Authenticator or Google Authenticator).</li><li style="margin-top:6px">Scan this code.</li></ol><div class="row" style="justify-content:center;margin:16px 0"><div class="qr" role="img" aria-label="QR code (sample)"></div></div><p class="tiny muted" style="text-align:center">Can't scan? Enter this key: <b style="font-family:ui-monospace,Consolas,monospace">SAMP LEKE YONL Y000</b></p><div class="field" style="margin-top:14px"><span class="label">Enter the 6-digit code to finish</span><div class="otp">${[1, 2, 3, 4, 5, 6].map((n) => `<input inputmode="numeric" maxlength="1" aria-label="Digit ${n}" />`).join('')}</div></div>`, '<button class="btn" data-act="close">Cancel</button><button class="btn primary" data-act="codes">Turn on</button>'),
    codes: () => openSheet('Your recovery codes', `<div class="notice warn">${I('key')}<span>Each code gets you in once if you lose your phone. Save them somewhere safe, like a printed page in a drawer. We won't show them again.</span></div><div class="codes" style="margin-top:14px">${['7QK2-M9XD', 'B4HN-2LTR', 'W8CP-K3ZE', 'R6YD-9QJV', 'N2FS-7MBX', 'H5LA-4WKC', 'T9GE-6PDN', 'Z3UV-8RHQ', 'C7MJ-5XTB', 'P4KW-2NEY'].map((c) => `<span>${c}</span>`).join('')}</div><p class="tiny muted" style="margin-top:8px">Sample codes. Making new codes cancels the old ones.</p>`, '<button class="btn">Print</button><button class="btn">Download</button><button class="btn primary" data-act="close-toast" data-msg="Recovery codes saved.">I\'ve saved them</button>'),
    'sess-out': (e, el) => { S.sessions = S.sessions.filter((s) => s.id !== el.dataset.id); render(); toast('Signed out of that device.', 'logout'); },
    'sess-all': () => { S.sessions = S.sessions.filter((s) => s.current); render(); toast('Signed out everywhere else.', 'logout'); },
    noop: () => {},
  };

  // ------------------------------------------------------------------ render & events
  function render() {
    const h = location.hash || '#/login';
    S.route = h;
    const [, a, b] = h.split('/');
    const app = $('#app');
    let html;
    if (a === 'login') html = viewLogin(b);
    else if (a === 'dashboard') html = viewDashboard();
    else if (a === 'requests') html = b ? viewRequest(b) : viewRequests();
    else if (a === 'website') html = viewWebsite(b || 'home');
    else if (a === 'services') html = viewServices();
    else if (a === 'gallery') html = viewGallery();
    else if (a === 'media') html = viewMedia();
    else if (a === 'testimonials') html = viewTestimonials();
    else if (a === 'settings') html = viewSettings();
    else if (a === 'notifications') html = viewNotifications();
    else if (a === 'account') html = viewAccount();
    else if (a === 'publishing') html = viewPublishing();
    else html = viewDashboard();
    app.innerHTML = html;
    const j = $('#jump');
    const cur = SCREENS.find(([k]) => k.replace('phone:', '') === h && k.startsWith('phone:') === (S.device === 'phone')) || SCREENS.find(([k]) => k.replace('phone:', '') === h);
    if (cur) j.value = cur[0];
  }

  document.addEventListener('click', (e) => {
    const contact = e.target.closest('[data-contact]');
    if (contact) { e.preventDefault(); toast(`${contact.dataset.contact}. On a phone this opens your ${contact.textContent.trim() === 'Email' ? 'email app' : 'phone app'}.`, 'phone'); return; }
    const filter = e.target.closest('a[data-filter]');
    if (filter) S.filter = { q: '', status: filter.dataset.filter, service: 'All', range: 'Any time' };
    const row = e.target.closest('tr[data-href]');
    if (row && !e.target.closest('a,button')) { location.hash = row.dataset.href; return; }
    const el = e.target.closest('[data-act]');
    if (!el || el.disabled) return;
    if (el.tagName === 'INPUT') return; // toggles handled on change
    const fn = actions[el.dataset.act];
    if (fn) fn(e, el);
  });
  document.addEventListener('change', (e) => {
    const el = e.target;
    if (el.matches('input[type="checkbox"][data-act]')) {
      const id = el.dataset.id;
      if (el.dataset.act === 'svc-web') { const s = S.services.find((x) => x.id === id); s.web = el.checked; if (!s.web) s.quote = false; S.edit.dirty = true; render(); toast(s.web ? `${s.name} will show on the website.` : `${s.name} will be hidden. Past requests keep it.`, 'eye'); }
      if (el.dataset.act === 'svc-quote') { const s = S.services.find((x) => x.id === id); s.quote = el.checked; S.edit.dirty = true; render(); }
      if (el.dataset.act === 'g-pub') { const g = S.gallery.find((x) => x.id === id); g.published = el.checked; S.edit.dirty = true; render(); }
      if (el.dataset.act === 't-pub') { const t = S.testimonials.find((x) => x.id === id); t.published = el.checked; S.edit.dirty = true; render(); }
    }
    if (el.id === 'svc') { S.filter.service = el.value; $('#rows').innerHTML = requestRows(); $('#rcount').textContent = `${filtered().length} requests shown`; }
    if (el.id === 'rng') { S.filter.range = el.value; $('#rows').innerHTML = requestRows(); $('#rcount').textContent = `${filtered().length} requests shown`; }
  });
  document.addEventListener('input', (e) => {
    const el = e.target;
    if (el.id === 'q') { S.filter.q = el.value; $('#rows').innerHTML = requestRows(); $('#rcount').textContent = `${filtered().length} requests shown`; return; }
    const fid = el.dataset?.field;
    if (fid) {
      const val = el.isContentEditable ? el.textContent : el.value;
      for (const p of Object.values(CONTENT)) for (const s of p.sections) for (const f of s.fields || []) if (f.id === fid) f.value = val;
      const c = document.querySelector(`[data-count-for="${fid}"]`);
      if (c) { const f = Object.values(CONTENT).flatMap((p) => p.sections).flatMap((s) => s.fields || []).find((x) => x.id === fid); c.textContent = `${val.length} / ${f.max}`; c.classList.toggle('over', val.length > f.max); }
      if (!S.edit.dirty) { S.edit.dirty = true; const bar = $('.pubbar'); if (bar) bar.outerHTML = pubbar(S.page); }
    }
  });
  document.addEventListener('submit', (e) => {
    e.preventDefault();
    const f = e.target.dataset.form;
    if (f === 'login') location.hash = '#/login/code';
    if (f === 'code') { location.hash = '#/dashboard'; toast('Welcome back, Linda.', 'sparkle'); }
    if (f === 'forgot') location.hash = '#/login/sent';
  });
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && $('.overlay')) closeSheet(); });

  // Review controls
  const jump = $('#jump');
  jump.innerHTML = SCREENS.map(([k, l]) => `<option value="${k}">${l}</option>`).join('');
  jump.addEventListener('change', () => {
    const v = jump.value;
    setDevice(v.startsWith('phone:') ? 'phone' : S.device === 'phone' && !v.startsWith('phone:') ? 'desktop' : S.device);
    location.hash = v.replace('phone:', '');
    render();
  });
  function setDevice(d) {
    S.device = d;
    $('#stage').classList.toggle('phone', d === 'phone');
    $$('[data-device]').forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.device === d)));
    closeSheet(true);
  }
  $$('[data-device]').forEach((b) => b.addEventListener('click', () => { setDevice(b.dataset.device); render(); }));

  window.addEventListener('hashchange', () => { closeSheet(true); render(); const m = $('#main'); if (m) m.focus({ preventScroll: true }); (S.device === 'phone' ? $('#frame') : window).scrollTo(0, 0); });
  if (!location.hash) location.hash = '#/login';
  render();
})();
