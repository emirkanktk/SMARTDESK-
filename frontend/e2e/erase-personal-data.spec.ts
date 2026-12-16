import { acceptNextDialog, expect, submitSignIn, test } from './support';

// Erasing a former employee's personal data (ADR-0074): once their account is switched off, an
// Admin erases it from the accounts screen; the row is a former user with nothing left to change,
// and the old email and password no longer sign anyone in.

const PASSWORD = 'E2e-Pass-123!';

test("an admin erases a former employee's personal data, leaving a former user", async ({
  open,
  visit,
  admin,
}) => {
  const id = Date.now().toString(36);
  const name = `E2E Leaver ${id}`;
  const email = `e2e-leaver-${id}@example.com`;
  const created = await admin.post('users', {
    data: {
      firstName: 'E2E',
      lastName: `Leaver ${id}`,
      email,
      role: 'Employee',
      password: PASSWORD,
    },
  });
  expect(created.status(), 'create the account').toBe(201);
  const account = (await created.json()) as { id: string };

  const page = await open('admin');
  await page.goto('/admin/users');
  await page.locator('#search').fill(email);
  const row = page.locator('tbody tr', { hasText: email });
  await expect(row.getByRole('button', { name: 'Erase personal data' })).toHaveCount(0);

  acceptNextDialog(page);
  await row.getByRole('button', { name: 'Disable' }).click();
  await expect(page.getByText(`${name} is disabled.`)).toBeVisible();
  acceptNextDialog(page);
  await row.getByRole('button', { name: 'Erase personal data' }).click();
  await expect(page.getByText(`The personal data of ${name} was erased.`)).toBeVisible();

  const erased = (await (await admin.get('users')).json()) as {
    id: string;
    displayName: string;
    email: string;
    erasedAt: string | null;
  }[];
  expect(erased.find((a) => a.id === account.id)).toMatchObject({
    displayName: 'Former user',
    email: '',
  });

  await page.locator('#search').fill('');
  const former = page.locator('tbody tr', { hasText: 'Personal data erased' }).first();
  await expect(former).toContainText('Former user');
  await expect(former.getByRole('button')).toHaveCount(0);
  await expect(former.locator('select')).toHaveCount(0);

  const visitor = await visit();
  await submitSignIn(visitor, email, PASSWORD);
  await expect(visitor.locator('.alert-error')).toBeVisible();
});
