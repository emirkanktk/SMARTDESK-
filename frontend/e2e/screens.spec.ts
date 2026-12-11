import AxeBuilder from '@axe-core/playwright';
import { APIRequestContext, Page } from '@playwright/test';
import { expect, retire, test } from './support';

// Every screen, in Turkish (the default, and the longer words) and in both colour themes:
// nothing axe finds against WCAG 2.1 AA and its best practices, and nothing wider than a
// 390px phone. One test per user and theme, with soft checks, so a run lists every screen
// that fails.

interface Screen {
  path: string;
  /** Brings the screen into the state worth checking, e.g. with search results. */
  act?: (page: Page) => Promise<void>;
}

const PUBLIC: Screen[] = [
  { path: '/' },
  { path: '/login' },
  { path: '/register' },
  { path: '/forgot-password' },
  { path: '/reset-password' },
];

/** The visitors the screens register, called off afterwards (ADR-0069). */
const SCREENS_VISITOR = 'E2E screens visitor';

const ADMIN: Screen[] = [
  { path: '/dashboard' },
  { path: '/resources' },
  { path: '/resources/new' },
  {
    path: '/availability',
    act: async (page) => {
      await page.locator('form button[type=submit]').click();
      await expect(page.locator('.results')).toBeVisible();
    },
  },
  { path: '/calendar' },
  { path: '/calendar?view=month' },
  { path: '/floor-plan' },
  {
    path: '/floor-plan',
    act: async (page) => {
      await page.locator('button.arrange').click();
      await expect(page.locator('.arrange-panel')).toBeVisible();
    },
  },
  { path: '/reservations/new' },
  { path: '/reservations/mine' },
  { path: '/inbox' },
  { path: '/visitors' },
  {
    path: '/visitors',
    act: async (page) => {
      await page.locator('#visitor-name').fill(SCREENS_VISITOR);
      await page.locator('form button[type=submit]').click();
      await expect(page.locator('.invitation')).toBeVisible();
    },
  },
  {
    path: '/visitors',
    act: async (page) => {
      await page.locator('#tab-reception').click();
      await expect(page.locator('#visitors-panel').locator('.visits, .empty')).toBeVisible();
    },
  },
  { path: '/admin' },
  { path: '/admin/users' },
  { path: '/admin/reports' },
  { path: '/admin/blocks' },
  { path: '/admin/rules' },
  { path: '/admin/approvals' },
  { path: '/admin/history' },
  { path: '/admin/announcements' },
  { path: '/issues' },
  { path: '/resources/qr-labels' },
  { path: '/guide' },
  { path: '/change-password' },
  {
    path: '/profile',
    // With quiet hours ticked, so their times are checked too; nothing is saved.
    act: async (page) => {
      await page.locator('#notification-preferences input[formcontrolname=quiet]').check();
      await expect(page.locator('#quiet-from')).toBeVisible();
    },
  },
];

// A manager's booking form has the list of whom to invite (ADR-0032), and their inbox the
// answers.
const MANAGER: Screen[] = [
  { path: '/team' },
  { path: '/issues' },
  { path: '/resources/qr-labels' },
  { path: '/resources' },
  { path: '/floor-plan' },
  { path: '/reservations/new' },
  { path: '/inbox' },
  { path: '/guide' },
];

const PHONE = { width: 390, height: 844 };

/** A visitor of the admin's, expected now, and the path of their invitation (ADR-0069). */
async function visitor(admin: APIRequestContext): Promise<{ path: string }> {
  const created = await admin.post('visits', {
    data: {
      visitorName: SCREENS_VISITOR,
      visitorCompany: 'E2E',
      expectedAt: new Date().toISOString(),
      note: 'Checked with axe, in both themes.',
      welcomeOnLobby: false,
    },
  });
  expect(created.status(), 'register a visitor').toBe(201);
  const { link } = (await created.json()) as { link: string };
  return { path: link.replace(/^https?:\/\/[^/]+/, '') };
}

/** Calls off the visitors the screens registered. */
async function callOffVisitors(admin: APIRequestContext): Promise<void> {
  const mine = (await (await admin.get('visits/mine')).json()) as {
    id: string;
    visitorName: string;
  }[];
  for (const visit of mine.filter((v) => v.visitorName === SCREENS_VISITOR)) {
    await admin.delete(`visits/${visit.id}`);
  }
}

/**
 * A room of its own that asks for check-in, and the path its QR code opens: the page without an
 * account (ADR-0050) needs both.
 */
async function roomWithCode(admin: APIRequestContext): Promise<{ id: string; path: string }> {
  const types = (await (await admin.get('resource-types')).json()) as { id: string }[];
  const created = await admin.post('resources', {
    data: {
      name: `E2E screens ${Date.now().toString(36).toUpperCase()}`,
      resourceTypeId: types[0].id,
      capacity: 4,
      location: 'E2E floor',
      features: ['TV'],
      teamIds: [],
      checkInRequired: true,
    },
  });
  expect(created.status(), 'create the room').toBe(201);
  const { id } = (await created.json()) as { id: string };
  const { url } = (await (await admin.get(`resources/${id}/check-in-code`)).json()) as {
    url: string;
  };
  return { id, path: url.replace(/^https?:\/\/[^/]+/, '') };
}

async function check(page: Page, screens: Screen[]): Promise<void> {
  for (const screen of screens) {
    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto(screen.path);
    await settle(page);
    await screen.act?.(page);

    const { violations } = await new AxeBuilder({ page })
      .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'best-practice'])
      .analyze();
    const found = violations.map(
      (v) => `${v.id} x${v.nodes.length}: ${v.nodes[0]?.target.join(' ') ?? ''}`,
    );
    expect.soft(found, `axe on ${screen.path}`).toEqual([]);

    await page.setViewportSize(PHONE);
    const [scrollWidth, clientWidth] = await page.evaluate(() => [
      document.documentElement.scrollWidth,
      document.documentElement.clientWidth,
    ]);
    expect
      .soft(scrollWidth, `sideways scroll at 390px on ${screen.path}`)
      .toBeLessThanOrEqual(clientWidth);
  }
}

/**
 * Loaded: no request in flight, no "…yükleniyor" / "…sayılıyor" left on screen, and the
 * screen's entrance over - axe would measure text halfway through fading in. Endless
 * animations (a drifting background, a pulsing dot) never finish, and don't fade text.
 */
async function settle(page: Page): Promise<void> {
  await page.waitForLoadState('networkidle');
  await expect(page.getByText(/yükleniyor…|sayılıyor…/)).toHaveCount(0);
  await page.waitForFunction(() =>
    document
      .getAnimations()
      .every(
        (a) => a.playState !== 'running' || a.effect?.getComputedTiming().endTime === Infinity,
      ),
  );
}

/** From the next page load on, in this theme (as if the user had picked it). */
async function useTheme(page: Page, theme: 'light' | 'dark'): Promise<void> {
  await page.context().addInitScript((t) => localStorage.setItem('smartdesk_theme', t), theme);
}

for (const theme of ['light', 'dark'] as const) {
  test.describe(`${theme} theme`, () => {
    test('the public pages', async ({ browser, admin }) => {
      const room = await roomWithCode(admin);
      const invitation = await visitor(admin);
      const context = await browser.newContext();
      const page = await context.newPage();
      await useTheme(page, theme);
      try {
        await check(page, [...PUBLIC, { path: room.path }, invitation]);
      } finally {
        await context.close();
        await retire(admin, room.id);
        await callOffVisitors(admin);
      }
    });

    test("an admin's screens", async ({ open, admin }) => {
      // Some twenty screens, each checked with axe and at phone width: more than the usual minute.
      test.slow();
      // One announcement on show, so the dashboard's card is checked too (ADR-0065).
      const posted = await admin.post('announcements', {
        data: {
          title: `E2E screens ${Date.now().toString(36)}`,
          body: 'Checked with axe, in both themes.',
          tone: 'Warning',
          endsAt: new Date(Date.now() + 60 * 60_000).toISOString(),
          notify: false,
        },
      });
      expect(posted.status(), 'post an announcement').toBe(201);
      const { id } = (await posted.json()) as { id: string };
      // And one visitor expected, so the visitors' lists have a row (ADR-0069).
      await visitor(admin);
      const page = await open('admin', 'tr');
      await useTheme(page, theme);
      try {
        await check(page, ADMIN);
      } finally {
        await admin.delete(`announcements/${id}`);
        await callOffVisitors(admin);
      }
    });

    test("a manager's screens", async ({ open }) => {
      const page = await open('manager', 'tr');
      await useTheme(page, theme);
      await check(page, MANAGER);
    });
  });
}
