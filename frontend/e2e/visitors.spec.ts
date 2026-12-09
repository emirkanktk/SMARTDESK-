import AxeBuilder from '@axe-core/playwright';
import { expect, test } from './support';

/** The path of an absolute link from the API, so the page keeps the test's base URL. */
const path = (url: string) => url.replace(/^https?:\/\/[^/]+/, '');

// Visitors (ADR-0069): an employee registers someone coming to see them and sends them the
// invitation link. The visitor opens it on their phone, without an account, and taps "I'm here":
// the host is told at once, and the lobby screens welcome the visitor by first name, as the host
// asked. On the way out, "I'm leaving", and the welcome is gone.
test("a visitor says they're here on their invitation, and their host is told at once", async ({
  admin,
  open,
  visit,
}) => {
  const stamp = Date.now().toString(36);
  const first = `Deniz${stamp}`;
  const name = `${first} Kaya`;
  // The lobby screen to watch, set up before anyone signs in on a page.
  const screenMade = await admin.post('lobby-screens', {
    data: { name: `E2E visitors ${stamp}`, location: null },
  });
  expect(screenMade.status(), 'set up a lobby screen').toBe(201);
  const lobbyScreen = (await screenMade.json()) as { screen: { id: string }; link: string };

  try {
    const host = await open('ayse');
    await host.goto('/visitors');
    await host.getByLabel('Name', { exact: true }).fill(name);
    await host.getByLabel('Company (optional)').fill('Acme');
    await host.getByLabel('A note for them (optional)').fill('Ask for me at the front desk.');
    await host.getByLabel('Welcome them on the lobby screens').check();
    await host.getByRole('button', { name: 'Register and get the invitation' }).click();
    const link = new URL(
      await host.getByRole('textbox', { name: "The visitor's link" }).inputValue(),
    );
    expect(link.pathname).toMatch(/^\/visit\/[0-9a-f-]{36}$/);
    expect(link.hash).toMatch(/^#[0-9a-f]{64}$/);
    const row = host.locator('.visit').filter({ hasText: name });
    await expect(row).toContainText('Expected');

    // A link with the wrong token opens nothing.
    const stranger = await visit();
    await stranger.goto(`${link.pathname}#${'0'.repeat(64)}`);
    await expect(stranger.getByText("This invitation isn't valid any more.")).toBeVisible();
    await expect(stranger.getByText(name)).toHaveCount(0);

    // The visitor's phone, never signed in: who they're seeing, when, and the host's note.
    const phone = await visit();
    await phone.setViewportSize({ width: 390, height: 844 });
    await phone.goto(path(link.href));
    await expect(phone.getByRole('heading', { level: 1 })).toHaveText(`Hello, ${name}`);
    await expect(phone.getByText('Ayşe Yılmaz is expecting you')).toBeVisible();
    await expect(phone.getByText('Ask for me at the front desk.')).toBeVisible();
    const { violations } = await new AxeBuilder({ page: phone })
      .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'best-practice'])
      .analyze();
    expect(violations.map((v) => v.id)).toEqual([]);

    await phone.getByRole('button', { name: "I'm here" }).click();
    await expect(phone.getByText('Welcome!')).toBeVisible();
    await expect(
      phone.getByText("Ayşe Yılmaz knows you're here, since", { exact: false }),
    ).toBeVisible();

    // The host is told at once, with a toast, and their list shows it without a reload.
    await expect(
      host.getByText(`Your visitor is here: ${name} (Acme)`, { exact: false }),
    ).toBeVisible();
    await expect(row).toContainText('Here since');

    // The lobby screen greets them by first name only, with their host's.
    const lobby = await visit();
    await lobby.goto(`/lobby${new URL(lobbyScreen.link).hash}`);
    const welcome = lobby.locator('app-lobby-welcome');
    await expect(welcome).toContainText(`Welcome, ${first}!`);
    await expect(welcome).toContainText('Ayşe will be right with you.');
    await expect(welcome).not.toContainText('Kaya');

    // The message stays in the inbox, and opens the visitors.
    await host.goto('/inbox');
    const message = host.locator('.message').filter({ hasText: `${name} (Acme)` });
    await expect(message.locator('.headline')).toContainText('Your visitor is here');
    await message.getByRole('link', { name: 'See your visitors' }).click();
    await expect(host).toHaveURL(/\/visitors$/);

    // On the way out. The link still opens their visit, which is over.
    await phone.getByRole('button', { name: "I'm leaving" }).click();
    await expect(phone.getByText('Goodbye, and thank you for coming.')).toBeVisible();
    await phone.reload();
    await expect(phone.getByText('Goodbye, and thank you for coming.')).toBeVisible();
    await expect(phone.getByRole('button', { name: "I'm here" })).toHaveCount(0);

    await lobby.reload();
    await expect(lobby.getByRole('heading', { level: 1 })).toHaveText(`E2E visitors ${stamp}`);
    await expect(lobby.getByText(`Welcome, ${first}!`)).toHaveCount(0);
    await host.reload();
    await expect(row).toContainText('Left at');
  } finally {
    await admin.delete(`lobby-screens/${lobbyScreen.screen.id}`);
  }
});
