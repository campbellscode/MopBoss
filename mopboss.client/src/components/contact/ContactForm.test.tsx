import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import type { InquiryPayload, SubmitOutcome } from '@/lib/contact/submit';

const submitSpy = vi.fn();
/** Outcomes the mocked adapter returns, in order; demo once the queue is empty. */
const outcomes: SubmitOutcome[] = [];

vi.mock('@/lib/contact/submit', async (importActual) => {
  const actual = await importActual<typeof import('@/lib/contact/submit')>();
  return {
    ...actual,
    submitInquiry: (...args: Parameters<typeof actual.submitInquiry>) => {
      submitSpy(...args);
      return Promise.resolve(outcomes.shift() ?? { ok: true, result: { mode: 'demo' } });
    },
  };
});

import { ContactForm } from './ContactForm';

beforeEach(() => {
  submitSpy.mockClear();
  outcomes.length = 0;
});

type User = ReturnType<typeof userEvent.setup>;
const sendButton = () => screen.getByRole('button', { name: /send to linda/i });
const sent = (call = 0) => submitSpy.mock.calls[call] as [InquiryPayload, string];

async function fillValid(user: User, method: 'Call me' | 'Text me' | 'Email me' = 'Call me') {
  await user.type(screen.getByLabelText('Your name'), 'Dana Smith');
  await user.click(screen.getByRole('radio', { name: method }));
  await user.type(screen.getByLabelText(/^Phone/), '(513) 555-0100');
  await user.type(screen.getByLabelText('City or ZIP code'), 'Mason');
  await user.selectOptions(
    screen.getByRole('combobox', { name: 'What can we help with?' }),
    'Deep Cleaning',
  );
  await user.type(screen.getByLabelText('Your message'), 'Three bedrooms and two cats.');
}

describe('ContactForm', () => {
  it('asks only how to reach them and what they need: no prices, sizes or addresses', () => {
    render(<ContactForm />);
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(
      "Let's talk about your home.",
    );
    expect(screen.getByRole('radio', { name: 'Call me' })).toBeInTheDocument();
    expect(screen.getByRole('radio', { name: 'Text me' })).toBeInTheDocument();
    expect(screen.getByRole('radio', { name: 'Email me' })).toBeInTheDocument();
    const service = screen.getByRole('combobox', { name: 'What can we help with?' });
    expect(within(service).getByRole('option', { name: 'Other / Not sure' })).toBeInTheDocument();
    expect(within(service).getByRole('option', { name: 'Deep Cleaning' })).toBeInTheDocument();

    const page = document.body.textContent ?? '';
    for (const retired of ['Bedrooms', 'Bathrooms', 'square feet', 'Street address', '$'])
      expect(page).not.toContain(retired);
    expect(page).not.toMatch(/instant quote|book now|confirmed/i);
  });

  it('explains what happens next with the published process steps', () => {
    render(
      <ContactForm
        steps={[
          { title: 'Reach Out', body: 'Call or message.' },
          { title: 'Arrange a Walkthrough', body: 'Linda visits.' },
          { title: 'Get Boss Clean', body: 'Mop Boss runs the mess.' },
        ]}
      />,
    );
    const aside = screen.getByRole('complementary', {
      name: 'What happens after you get in touch',
    });
    expect(
      within(aside)
        .getAllByRole('listitem')
        .map((li) => li.textContent),
    ).toEqual([
      '1Reach OutCall or message.',
      '2Arrange a WalkthroughLinda visits.',
      '3Get Boss CleanMop Boss runs the mess.',
    ]);
    expect(aside).toHaveTextContent(
      'Every quote is personal, given in person after the walkthrough.',
    );
  });

  it('shows every problem at once, marks the fields and focuses the first one, sending nothing', async () => {
    const user = userEvent.setup();
    render(<ContactForm />);
    await user.click(sendButton());

    expect(screen.getByText('Please fix 5 things below.')).toBeInTheDocument();
    expect(screen.getByLabelText('Your name')).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByLabelText('Your name')).toHaveAccessibleDescription('Add your name.');
    expect(screen.getByText('Choose how Linda should reach you.')).toBeInTheDocument();
    expect(screen.getByLabelText('City or ZIP code')).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByLabelText('Your message')).toHaveAttribute('aria-invalid', 'true');
    await waitFor(() => expect(screen.getByLabelText('Your name')).toHaveFocus());
    expect(submitSpy).not.toHaveBeenCalled();
  });

  it('asks for the contact detail that matches the preferred method', async () => {
    const user = userEvent.setup();
    render(<ContactForm />);
    await fillValid(user, 'Email me');
    expect(screen.getByLabelText(/^Email\s*\(/)).toBeRequired();
    expect(screen.getByLabelText(/^Phone/)).not.toBeRequired();
    await user.click(sendButton());
    expect(screen.getByText('Add an email address so Linda can email you.')).toBeInTheDocument();
    expect(submitSpy).not.toHaveBeenCalled();

    await user.click(screen.getByRole('radio', { name: 'Text me' }));
    await user.clear(screen.getByLabelText(/^Phone/));
    expect(
      screen.getByText('Add a phone number so Linda can call or text you.'),
    ).toBeInTheDocument();
    expect(screen.getByText('(needed to text you)')).toBeInTheDocument();
  });

  it('sends the inquiry and confirms it without promising a walkthrough or appointment', async () => {
    outcomes.push({ ok: true, result: { mode: 'live', reference: 'MB-7K3Q9X' } });
    const user = userEvent.setup();
    render(<ContactForm />);
    await fillValid(user);
    await user.click(sendButton());

    await waitFor(() => expect(screen.getByRole('heading', { level: 1 })).toHaveFocus());
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Thanks, Dana.');
    expect(screen.getByText('MB-7K3Q9X')).toBeInTheDocument();
    expect(
      screen.getByText(/Mop Boss has received your inquiry. Linda will contact you/),
    ).toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/confirmed|booked|appointment is|scheduled/i);

    const [payload, key] = sent();
    expect(payload).toMatchObject({
      name: 'Dana Smith',
      phone: '(513) 555-0100',
      preferredContact: 'Call',
      location: 'Mason',
      serviceKey: 'deep',
      service: 'Deep Cleaning',
      message: 'Three bedrooms and two cats.',
      website: '',
    });
    expect(key).toMatch(/^[0-9a-f-]{36}$/);
  });

  it('asks how often only for residential cleaning and sends the answer', async () => {
    const user = userEvent.setup();
    render(<ContactForm />);
    await fillValid(user);
    expect(screen.queryByRole('combobox', { name: /How often/ })).toBeNull();
    await user.selectOptions(
      screen.getByRole('combobox', { name: 'What can we help with?' }),
      'Residential Cleaning',
    );
    await user.selectOptions(screen.getByRole('combobox', { name: /How often/ }), 'Monthly');
    await user.click(sendButton());
    await waitFor(() => expect(submitSpy).toHaveBeenCalled());
    expect(sent()[0]).toMatchObject({
      serviceKey: 'residential',
      service: 'Residential Cleaning',
      frequency: 'Monthly',
    });
  });

  it('no longer offers move-in / move-out or a separate recurring service', () => {
    render(<ContactForm />);
    const service = screen.getByRole('combobox', { name: 'What can we help with?' });
    expect(within(service).queryByRole('option', { name: /Move-In/ })).toBeNull();
    expect(within(service).queryByRole('option', { name: /Recurring/ })).toBeNull();
  });

  it('sends Other / Not sure with its own key', async () => {
    const user = userEvent.setup();
    render(<ContactForm />);
    await fillValid(user);
    await user.selectOptions(
      screen.getByRole('combobox', { name: 'What can we help with?' }),
      'Other / Not sure',
    );
    await user.click(sendButton());
    await waitFor(() => expect(submitSpy).toHaveBeenCalled());
    expect(sent()[0]).toMatchObject({ serviceKey: 'not-sure', service: 'Other / Not sure' });
  });

  it('keeps everything after an uncertain send and retries with the same key', async () => {
    outcomes.push({ ok: false, failure: 'uncertain' });
    const user = userEvent.setup();
    render(<ContactForm />);
    await fillValid(user);
    await user.click(sendButton());

    expect(await screen.findByText(/couldn't confirm your message reached us/)).toBeInTheDocument();
    expect(screen.getByLabelText('Your name')).toHaveValue('Dana Smith');
    await user.click(sendButton());
    await waitFor(() => expect(submitSpy).toHaveBeenCalledTimes(2));
    expect(sent(1)[1]).toBe(sent(0)[1]);
  });

  it('draws a new key once the details change', async () => {
    outcomes.push({ ok: false, failure: 'uncertain' });
    const user = userEvent.setup();
    render(<ContactForm />);
    await fillValid(user);
    await user.click(sendButton());
    await screen.findByText(/couldn't confirm/);
    await user.type(screen.getByLabelText('Your message'), ' Mornings are best.');
    await user.click(sendButton());
    await waitFor(() => expect(submitSpy).toHaveBeenCalledTimes(2));
    expect(sent(1)[1]).not.toBe(sent(0)[1]);
  });

  it('offers the current services when the chosen one was switched off, keeping the rest', async () => {
    outcomes.push({
      ok: false,
      failure: 'service-unavailable',
      services: [{ key: 'residential', name: 'Residential Cleaning', hint: 'The regular reset' }],
    });
    const user = userEvent.setup();
    render(<ContactForm />);
    await fillValid(user);
    await user.click(sendButton());

    expect(await screen.findByText(/That service isn't offered right now/)).toBeInTheDocument();
    const service = screen.getByRole('combobox', { name: 'What can we help with?' });
    expect(service).toHaveValue('');
    expect(within(service).queryByRole('option', { name: 'Deep Cleaning' })).toBeNull();
    expect(within(service).getByRole('option', { name: 'Other / Not sure' })).toBeInTheDocument();
    expect(screen.getByLabelText('Your message')).toHaveValue('Three bedrooms and two cats.');
  });

  it('says plainly when nothing was sent in demo mode', async () => {
    const user = userEvent.setup();
    render(<ContactForm />);
    await fillValid(user);
    await user.click(sendButton());
    expect(await screen.findByText('Demo only · nothing was sent')).toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Nothing was sent, Dana.');
  });

  it('hides the honeypot from people and keyboards', () => {
    const { container } = render(<ContactForm />);
    const trap = container.querySelector('input[name="website"]')!;
    expect(trap).toHaveAttribute('tabindex', '-1');
    expect(trap.closest('[aria-hidden="true"]')).not.toBeNull();
  });
});
