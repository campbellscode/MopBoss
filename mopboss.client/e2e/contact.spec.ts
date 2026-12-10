import { expect, test, type Page, type Route } from '@playwright/test';

/**
 * The contact journey against an intercepted API (the e2e build points at
 * http://127.0.0.1:5999, which never exists). Nothing is sent anywhere.
 */

type Reply = { status: number; body?: unknown };

async function fakeApi(page: Page, replies: Reply[]) {
  const keys: string[] = [];
  const bodies: unknown[] = [];
  await page.route('http://127.0.0.1:5999/api/inquiries', async (route: Route) => {
    const cors = {
      'access-control-allow-origin': 'http://127.0.0.1:3100',
      'access-control-allow-methods': 'POST',
      'access-control-allow-headers': 'content-type, idempotency-key',
    };
    if (route.request().method() === 'OPTIONS')
      return route.fulfill({ status: 204, headers: cors });
    keys.push(route.request().headers()['idempotency-key']);
    bodies.push(route.request().postDataJSON());
    const reply = replies.shift() ?? { status: 202, body: { reference: 'MB-7K3Q9X' } };
    return route.fulfill({
      status: reply.status,
      headers: cors,
      contentType: 'application/json',
      body: JSON.stringify(reply.body ?? {}),
    });
  });
  return { keys, bodies };
}

async function fill(page: Page) {
  await page.getByLabel('Your name').fill('Dana Smith');
  await page.getByRole('radio', { name: 'Text me' }).check();
  await page.getByLabel(/^Phone/).fill('(513) 555-0100');
  await page.getByLabel('City or ZIP code').fill('Mason');
  await page.getByLabel('What can we help with?').selectOption({ label: 'Deep Cleaning' });
  await page.getByLabel('Your message').fill('Three bedrooms and two cats.');
}

const send = (page: Page) => page.getByRole('button', { name: /^Send to Linda/ }).click();

test('a successful inquiry shows the reference and promises nothing more', async ({ page }) => {
  const api = await fakeApi(page, []);
  await page.goto('/contact', { waitUntil: 'networkidle' }); // hydrated before typing
  await fill(page);

  await send(page);

  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Thanks, Dana.');
  await expect(page.getByRole('heading', { level: 1 })).toBeFocused();
  await expect(page.getByText('MB-7K3Q9X')).toBeVisible();
  await expect(page.getByText(/Mop Boss has received your inquiry/)).toBeVisible();
  await expect(page.getByText(/demo/i)).toHaveCount(0);
  expect(api.keys).toHaveLength(1);
  expect(api.bodies[0]).toEqual({
    name: 'Dana Smith',
    phone: '(513) 555-0100',
    preferredContact: 'Text',
    location: 'Mason',
    serviceKey: 'deep',
    service: 'Deep Cleaning',
    message: 'Three bedrooms and two cats.',
    website: '',
    submittedAt: expect.any(String),
  });
});

test('validation is shown before anything is sent', async ({ page }) => {
  const api = await fakeApi(page, []);
  await page.goto('/contact', { waitUntil: 'networkidle' }); // hydrated before typing
  await page.getByRole('radio', { name: 'Email me' }).check();
  await send(page);

  await expect(page.getByText('Please fix 5 things below.')).toBeVisible();
  await expect(page.getByLabel('Your name')).toBeFocused();
  await expect(page.getByText('Add an email address so Linda can email you.')).toBeVisible();
  expect(api.keys).toHaveLength(0);
});

test('an uncertain send keeps the answers and the retry reuses the same key', async ({ page }) => {
  const api = await fakeApi(page, [{ status: 503 }]);
  await page.goto('/contact', { waitUntil: 'networkidle' }); // hydrated before typing
  await fill(page);

  await send(page);
  await expect(page.getByRole('alert').filter({ hasText: "couldn't confirm" })).toBeVisible();
  await expect(page.getByLabel('Your message')).toHaveValue('Three bedrooms and two cats.');

  await send(page);
  await expect(page.getByText('MB-7K3Q9X')).toBeVisible();
  expect(api.keys).toHaveLength(2);
  expect(api.keys[1]).toBe(api.keys[0]);
});

test('rate limiting is explained, with the phone number', async ({ page }) => {
  await fakeApi(page, [{ status: 429 }]);
  await page.goto('/contact', { waitUntil: 'networkidle' }); // hydrated before typing
  await fill(page);

  await send(page);

  const alert = page.getByRole('alert').filter({ hasText: 'Too many messages' });
  await expect(alert).toBeVisible();
  await expect(alert.getByRole('link', { name: '(513) 319-4988' })).toBeVisible();
});

test('the form works on a phone-sized screen from the keyboard', async ({ page, browserName }) => {
  test.skip(browserName === 'webkit', 'WebKit does not Tab to buttons by default (macOS setting)');
  const api = await fakeApi(page, []);
  await page.setViewportSize({ width: 375, height: 812 });
  await page.goto('/contact', { waitUntil: 'networkidle' }); // hydrated before typing

  await page.getByLabel('Your name').focus();
  await page.keyboard.type('Dana Smith');
  await page.keyboard.press('Tab');
  await page.keyboard.press('Space'); // the first method, Call me
  await expect(page.getByRole('radio', { name: 'Call me' })).toBeChecked();
  await page.getByLabel(/^Phone/).fill('5135550100');
  await page.getByLabel('City or ZIP code').fill('45040');
  await page.getByLabel('What can we help with?').selectOption({ label: 'Other / Not sure' });
  await page.getByLabel('Your message').fill('Moving out next month.');
  await page.getByRole('button', { name: /^Send to Linda/ }).focus();
  await page.keyboard.press('Enter');

  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Thanks, Dana.');
  expect(api.bodies[0]).toMatchObject({ serviceKey: 'not-sure', preferredContact: 'Call' });
  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
  );
  expect(overflow).toBeLessThanOrEqual(0);
});
