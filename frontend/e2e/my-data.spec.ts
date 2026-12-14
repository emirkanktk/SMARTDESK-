import { readFile } from 'node:fs/promises';
import { apiAs, day, expect, slot, test } from './support';

interface MyDataFile {
  timeZone: string;
  account: { email: string; firstName: string };
  signIns: { method: string | null }[];
  bookings: { id: string; resource: string; note: string | null; start: string }[];
  history: { changes: { property: string; old: string | null; new: string | null }[] }[];
}

// "Download my data" on the profile (ADR-0073): one file with everything kept about the person,
// their bookings among it, and no secret.
test('someone downloads everything kept about them from their profile as one file', async ({
  open,
  resource,
}) => {
  const when = slot(2, 9);
  const ayseApi = await apiAs('ayse');
  const booked = await ayseApi.post('reservations', {
    data: {
      resourceId: resource.id,
      startDateTime: when.start.toISOString(),
      endDateTime: when.end.toISOString(),
      note: 'My data check',
      reminderMinutes: null,
    },
  });
  expect(booked.status()).toBe(201);
  const reservation = (await booked.json()) as { id: string };
  await ayseApi.dispose();

  const ayse = await open('ayse');
  await ayse.goto('/profile');
  const card = ayse.getByRole('region', { name: 'Your data' });
  await expect(card).toContainText("Passwords, keys and secret links aren't in it.");
  const downloading = ayse.waitForEvent('download');
  await card.getByRole('button', { name: 'Download my data' }).click();
  const download = await downloading;

  expect(download.suggestedFilename()).toBe(`smartdesk-my-data-${day(new Date())}.json`);
  await expect(
    ayse.getByText(`Your data was downloaded as ${download.suggestedFilename()}.`),
  ).toBeVisible();
  const text = await readFile((await download.path())!, 'utf8');
  const file = JSON.parse(text) as MyDataFile;
  expect(file.account).toMatchObject({ email: 'employee1@smartdesk.local', firstName: 'Ayşe' });
  expect(file.signIns.some((s) => s.method === 'Password')).toBe(true);
  expect(file.bookings).toContainEqual(
    expect.objectContaining({ id: reservation.id, resource: resource.name, note: 'My data check' }),
  );
  // Each time on the office's clock, with its offset.
  expect(file.bookings.find((b) => b.id === reservation.id)!.start).toMatch(/[+-]\d{2}:\d{2}$/);
  // No secret: a password set or changed is in the history as "***", never its hash.
  const passwordChanges = file.history
    .flatMap((entry) => entry.changes)
    .filter((change) => change.property === 'PasswordHash');
  expect(passwordChanges.every((c) => [null, '***'].includes(c.old) && c.new === '***')).toBe(true);
  expect(text).not.toMatch(/AQAAAA|tokenHash|p256dh/i);
});
