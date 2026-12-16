import { APIRequestContext, request } from '@playwright/test';
import { API_URL, expect, retire, slot, submitSignIn, test } from './support';

// The usual desk on the dashboard (ADR-0075): someone who has booked a desk twice finds it on
// their dashboard with the next days at their usual time, and books one with a tap.

const TEMPORARY = 'E2e-Temp-123!';
const PASSWORD = 'E2e-Desk-Habit-1!';

/** An API client signed in with these credentials, answered in English. */
async function apiWith(email: string, password: string): Promise<APIRequestContext> {
  const baseURL = `${API_URL}/`;
  const anonymous = await request.newContext({ baseURL, ignoreHTTPSErrors: true });
  const response = await anonymous.post('auth/login', { data: { email, password } });
  expect(response.ok(), `API sign-in as ${email}`).toBe(true);
  const { accessToken } = (await response.json()) as { accessToken: string };
  await anonymous.dispose();
  return request.newContext({
    baseURL,
    ignoreHTTPSErrors: true,
    extraHTTPHeaders: { Authorization: `Bearer ${accessToken}`, 'Accept-Language': 'en' },
  });
}

test('the desk someone books most is on their dashboard, and a tap books the next day', async ({
  visit,
  admin,
}) => {
  const id = Date.now().toString(36).toUpperCase();
  const floor = `E2E floor ${id}`;
  const types = (await (await admin.get('resource-types')).json()) as {
    id: string;
    name: string;
  }[];
  const deskType = types.find((type) => type.name === 'Desk')!;
  const desk = await admin.post('resources', {
    data: { name: `E2E Desk ${id}`, resourceTypeId: deskType.id, capacity: 1, location: floor },
  });
  expect(desk.status(), 'create the desk').toBe(201);
  const { id: deskId, name: deskName } = (await desk.json()) as { id: string; name: string };

  // Someone new, with their own password.
  const email = `e2e-habit-${id.toLowerCase()}@example.com`;
  const created = await admin.post('users', {
    data: {
      firstName: 'E2E',
      lastName: `Habit ${id}`,
      email,
      role: 'Employee',
      password: TEMPORARY,
    },
  });
  expect(created.status(), 'create the account').toBe(201);
  const temporary = await apiWith(email, TEMPORARY);
  const changed = await temporary.post('auth/change-password', {
    data: { currentPassword: TEMPORARY, newPassword: PASSWORD },
  });
  expect(changed.ok(), 'choose a password').toBe(true);
  await temporary.dispose();
  const employee = await apiWith(email, PASSWORD);

  try {
    // Booked twice already, weeks ahead, 09:00-18:00.
    for (const days of [20, 21]) {
      const { start, end } = slot(days, 9, 9 * 60);
      const booked = await employee.post('reservations', {
        data: {
          resourceId: deskId,
          startDateTime: start.toISOString(),
          endDateTime: end.toISOString(),
        },
      });
      expect(booked.status(), `book the desk ${days} days ahead`).toBe(201);
    }

    const page = await visit();
    await submitSignIn(page, email, PASSWORD);
    await page.waitForURL('**/dashboard');

    const card = page.locator('app-dashboard-usual-desk');
    await expect(card.getByRole('heading', { name: 'Your usual desk' })).toBeVisible();
    await expect(card.locator('.desk')).toContainText(deskName);
    await expect(card.locator('.desk')).toContainText(floor);
    await expect(card.locator('.why')).toHaveText("You've booked it 2 times lately.");

    const first = card.locator('.day').first();
    await first.getByRole('button', { name: `Book ${deskName} (${floor}):`, exact: false }).click();

    await expect(page.getByText(`Booked: ${deskName},`)).toBeVisible();
    await expect(first.locator('.note')).toHaveText('Booked');
    await expect(first.getByRole('button')).toHaveCount(0);
    // The booking is theirs, and counts towards the habit.
    const usual = (await (await employee.get('dashboard/usual-desk')).json()) as {
      timesBooked: number;
    };
    expect(usual.timesBooked).toBe(3);
  } finally {
    await employee.dispose();
    await retire(admin, deskId);
  }
});
