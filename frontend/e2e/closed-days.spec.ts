import { apiAs, bookingLink, day, expect, slot, test } from './support';

const NAME = 'E2E closed day';

// Closing the office for a day (ADR-0071): the Admin sees the bookings it takes before closing
// it, their people hear why, and nothing is booked for it any more. A day no other test books,
// opened again at the end: a closed day closes the office for every test after this one.
test('an admin closes the office for a day, its bookings go, and it can no longer be booked', async ({
  admin,
  open,
  resource,
}) => {
  const when = slot(120, 10);
  const date = day(when.start);
  const ayseApi = await apiAs('ayse');
  try {
    const booked = await ayseApi.post('reservations', {
      data: {
        resourceId: resource.id,
        startDateTime: when.start.toISOString(),
        endDateTime: when.end.toISOString(),
      },
    });
    expect(booked.status(), 'book the day').toBe(201);

    const page = await open('admin');
    await page.goto('/admin/rules');
    const section = page.locator('app-closed-days');
    await section.getByLabel('Day', { exact: true }).fill(date);
    await section.getByLabel('Why').fill(NAME);

    // What it would do, before it's done.
    await expect(section.locator('.plan .summary')).toContainText('Bookings it runs into: 1.');
    await expect(section.locator('.booking')).toContainText(resource.name);
    await expect(section.locator('.booking .fate')).toHaveText('Cancelled');
    await section
      .getByRole('button', { name: 'Close it, cancelling or cutting short the bookings (1)' })
      .click();
    await expect(
      page.getByText(/^The office is closed on .*\. Bookings cancelled or cut short: 1\.$/),
    ).toBeVisible();
    await expect(section.locator('.day', { hasText: NAME })).toContainText('All day');

    // Its owner hears why, and can't book the day again.
    const ayse = await open('ayse');
    await ayse.goto('/inbox');
    const message = ayse.locator('li.message', {
      hasText: "closed the office, so a booking you're on was cancelled",
    });
    await expect(message.first()).toContainText(NAME);

    await ayse.goto(bookingLink(resource, when));
    await ayse.getByRole('button', { name: 'Book', exact: true }).click();
    await expect(
      ayse.getByText(new RegExp(`^The office is closed on .*: ${NAME}\\.$`)),
    ).toBeVisible();
    await expect(ayse).toHaveURL(/\/reservations\/new/);
  } finally {
    await ayseApi.dispose();
    // Open again, for the tests after this one.
    const closed = (await (await admin.get(`closed-days?from=${date}&to=${date}`)).json()) as {
      id: string;
    }[];
    for (const { id } of closed) {
      await admin.delete(`closed-days/${id}`);
    }
  }
});
