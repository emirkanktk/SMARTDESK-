import { apiAs, expect, test } from './support';

const EVERYTHING = {
  morningSummary: true,
  reminders: true,
  meetings: true,
  bookings: true,
  visitors: true,
  announcements: true,
  quietFrom: null,
  quietUntil: null,
};

// What reaches someone's devices, chosen on their profile (ADR-0072): a kind turned off and quiet
// hours are kept, and come back as they were saved.
test('notification choices are saved on the profile and kept', async ({ open }) => {
  const ayse = await apiAs('ayse');
  try {
    expect((await ayse.put('notification-preferences', { data: EVERYTHING })).ok()).toBe(true);

    const page = await open('ayse');
    await page.goto('/profile');
    const card = page.getByRole('region', { name: "What you're notified about" });
    await expect(card.getByRole('checkbox', { name: /^Meetings/ })).toBeChecked();
    await expect(card).toContainText('Each working day at 08:30');

    await card.getByRole('checkbox', { name: /^Meetings/ }).uncheck();
    await card.getByRole('checkbox', { name: /^Quiet hours/ }).check();
    await card.getByLabel('Until', { exact: true }).fill('06:30');
    await card.getByRole('button', { name: 'Save choices' }).click();
    await expect(page.getByText('Your notification choices are saved.')).toBeVisible();

    await page.reload();
    await expect(card.getByRole('checkbox', { name: /^Meetings/ })).not.toBeChecked();
    await expect(card.getByRole('checkbox', { name: /^Reminders/ })).toBeChecked();
    await expect(card.getByLabel('From', { exact: true })).toHaveValue('22:00');
    await expect(card.getByLabel('Until', { exact: true })).toHaveValue('06:30');
    await expect(card.getByRole('button', { name: 'Save choices' })).toBeDisabled();

    const saved = (await (await ayse.get('notification-preferences')).json()) as Record<
      string,
      unknown
    >;
    expect(saved).toMatchObject({ meetings: false, quietFrom: '22:00:00', quietUntil: '06:30:00' });
  } finally {
    await ayse.put('notification-preferences', { data: EVERYTHING });
    await ayse.dispose();
  }
});
