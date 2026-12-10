import type { Headline } from '@/components/ui/Type';

/**
 * The "Work with Mop Boss" page. NEW COPY (needs Linda's approval). Applications are stored,
 * emailed to Linda and listed in the Command Center; they are deleted after six months.
 */
export const careersCopy = {
  exit: 'Exit',
  eyebrow: 'Work with Mop Boss',
  heading: ['Join the ', { accent: 'boss crew.' }] as Headline,
  lead: 'Take pride in a spotless home? Tell Linda a little about yourself and the best way to reach you. She reads every application and will be in touch if there is a fit.',
  formLabel: 'Apply to work with Mop Boss',
  fields: {
    name: 'Your name',
    phone: 'Phone',
    email: 'Email',
    preferredContact: 'How should Linda reach you?',
    methods: { Call: 'Call me', Text: 'Text me', Email: 'Email me' },
    location: 'City or ZIP code',
    availability: 'What are you looking for?',
    experience: 'Cleaning experience',
    transportation: 'Do you have reliable transportation?',
    yes: 'Yes',
    no: 'No',
    about: 'Tell Linda about yourself',
    aboutHint:
      'Past cleaning work, the days and hours that suit you, anything you would like her to know.',
    choose: 'Choose one',
    optional: '(optional)',
    needed: '(needed to email you)',
  },
  errors: {
    name: 'Add your name.',
    phone: 'Add a phone number with at least 10 digits.',
    email: 'Check the email address, it looks incomplete.',
    emailNeeded: 'Add an email address so Linda can email you.',
    preferredContact: 'Choose how Linda should reach you.',
    location: 'Add your city or ZIP code.',
    availability: 'Choose full-time, part-time or either.',
    experience: 'Choose how much cleaning experience you have.',
    hasTransportation: 'Choose yes or no.',
    about: 'Tell Linda a little about yourself.',
    invalid: 'This can only be on one line, without special characters.',
  },
  errorSummary: (count: number) =>
    count === 1 ? 'Please fix 1 thing below.' : `Please fix ${count} things below.`,
  send: 'Send my application',
  sending: 'Sending…',
  privacy:
    'Your application goes only to Linda. It is deleted after six months, or sooner if you ask.',
  failures: {
    invalid:
      "Some of these details weren't accepted. Please check them and send again, or call Linda at",
    'rate-limited':
      'Too many messages came from this connection in the last few minutes. Please try again in about 10 minutes, or call Linda at',
    uncertain:
      "We couldn't confirm your application reached us. Everything you typed is still here: sending again is safe and won't create a duplicate. Or call Linda at",
    conflict: 'Something got out of step. Please send again, or call Linda at',
    unavailable: "Online applications aren't available right now. Please call Linda at",
  },
  done: {
    eyebrow: 'Application received',
    heading: (firstName: string): Headline => [
      'Thanks, ',
      { accent: `${firstName}.`, block: true },
    ],
    fallbackName: 'friend',
    referenceLabel: 'Your reference',
    body: 'Linda has your application and will be in touch if there is a fit. Questions? Call',
    home: 'Back to home',
  },
  demo: {
    eyebrow: 'Demo only',
    heading: (firstName: string): Headline => [
      'Nothing was sent, ',
      { accent: `${firstName}.`, block: true },
    ],
    body: 'This site is in demo mode, so your application was not sent. To reach Linda, call',
  },
  noScript: 'This application form needs JavaScript. You can also call Linda at',
  sheet: {
    title: 'What happens next',
    accent: 'no pressure',
    label: 'What happens after you apply',
    steps: [
      { title: 'Apply', body: 'A few details and a little about you. It takes two minutes.' },
      { title: 'Linda gets in touch', body: 'If there is a fit, she calls, texts or emails you.' },
      { title: 'Meet the boss', body: 'Talk it through, see how Mop Boss works, and get started.' },
    ],
    questions: 'Questions? Call Linda at',
  },
} as const;
