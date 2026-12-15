import { expect, test, type Page } from '@playwright/test';
import { readFileSync } from 'node:fs';

const PASSWORD = 'correct-horse-battery';
const CHANGED = 'a-different-long-password';

const userMenu = async (p: Page, name: string) => { await p.locator('details.user summary').click(); await p.getByRole('menuitem', { name }).click(); };
const fill = (p: Page, label: string, v: string) => p.getByLabel(label, { exact: false }).first().fill(v);
const ok = (p: Page) => p.getByRole('button', { name: 'OK' }).click();

test.describe.configure({ mode: 'serial' });

test('first run: create the administrator, build the hierarchy, upload and download a file', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.goto('/');

  await expect(page.getByText('Create the administrator account')).toBeVisible();
  await fill(page, 'Username', 'admin');
  await fill(page, 'Display name', 'Site Admin');
  await fill(page, 'Password', PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();

  await page.getByRole('button', { name: 'New customer' }).click(); await fill(page, 'Name', 'Customer A'); await ok(page);
  await page.locator('aside.tree').getByText('Customer A').click();
  await page.getByRole('button', { name: 'New site' }).click(); await fill(page, 'Name', 'Plant 1'); await ok(page);
  await page.locator('aside.tree').getByText('Plant 1').click();
  await page.getByRole('button', { name: 'New panel' }).click(); await fill(page, 'Name', 'Panel P1'); await ok(page);
  await page.locator('aside.tree').getByText('Panel P1').click();
  await page.getByRole('button', { name: 'New device' }).click(); await fill(page, 'Name', 'PLC-01');
  const next = () => page.getByRole('button', { name: 'Next' }).click();
  await next(); await fill(page, 'Manufacturer', 'Siemens');
  await expect(page.locator('#wz-model option[value="SIMATIC S7-1500"]')).toHaveCount(1);
  await fill(page, 'Model', 'SIMATIC S7-1500'); await next();
  await expect(page.locator('#wz-requiredSoftware option[value="TIA Portal"]')).toHaveCount(1);
  await fill(page, 'Required software', 'TIA Portal'); await next();
  await fill(page, 'IP address', '10.0.0.999'); await next();
  await expect(page.getByRole('alert')).toContainText('IP address is not valid');
  await fill(page, 'IP address', '10.0.0.10'); await next();
  await expect(page.getByText('SIMATIC S7-1500')).toBeVisible();
  await page.getByRole('button', { name: 'Create' }).click();
  await expect(page.getByRole('dialog', { name: 'New device' })).toBeHidden();
  await page.locator('aside.tree').getByText('PLC-01').click();
  await page.getByRole('button', { name: 'New item' }).click(); await fill(page, 'Name', 'Line1.ACD'); await ok(page);
  await page.getByRole('cell', { name: 'Line1.ACD' }).click();

  await page.getByRole('button', { name: 'Upload' }).click();
  await page.setInputFiles('input[type=file]', { name: 'Line1.ACD', mimeType: 'application/octet-stream', buffer: Buffer.from('hello vault') });
  await fill(page, 'Comment', 'Initial backup'); await ok(page);
  await page.getByRole('tab', { name: 'History' }).click();
  await expect(page.getByText('Initial backup')).toBeVisible();

  const [download] = await Promise.all([page.waitForEvent('download'), page.getByRole('link', { name: 'Download' }).click()]);
  expect(download.suggestedFilename()).toBe('Line1.ACD');
  expect(readFileSync((await download.path())!, 'utf8')).toBe('hello vault');
  expect(errors).toEqual([]);
});

test('the interface switches to French and back', async ({ page }) => {
  await page.goto('/');
  await fill(page, 'Username', 'admin'); await fill(page, 'Password', PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.getByLabel('Language').selectOption('fr-CA');
  await expect(page.getByRole('button', { name: 'Nouveau client' })).toBeVisible();
  await expect(page.locator('details.user summary')).toBeVisible();
  await page.getByLabel('Langue').selectOption('en');
  await expect(page.getByRole('button', { name: 'New customer' })).toBeVisible();
});

test('an administrator reads the audit trail and its integrity check passes', async ({ page }) => {
  await page.goto('/');
  await fill(page, 'Username', 'admin'); await fill(page, 'Password', PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.getByText('Tools', { exact: true }).click();
  await page.getByRole('menuitem', { name: 'Audit' }).click();
  await expect(page.getByRole('dialog', { name: 'Audit trail' })).toBeVisible();
  await expect(page.getByRole('cell', { name: 'login', exact: true }).first()).toBeVisible();
  await page.getByPlaceholder('Action').fill('login');
  await page.getByRole('button', { name: 'Filter' }).click();
  await page.getByRole('button', { name: 'Verify integrity' }).click();
  await expect(page.getByText('The trail is intact')).toBeVisible();
});

test('changing the password: the old one stops working, the new one signs in', async ({ page }) => {
  await page.goto('/');
  await fill(page, 'Username', 'admin'); await fill(page, 'Password', PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await userMenu(page, 'Password');
  await fill(page, 'Current password', PASSWORD);
  await page.getByLabel('New password (at least', { exact: false }).fill(CHANGED);
  await page.getByLabel('New password again').fill(CHANGED);
  await ok(page);
  await expect(page.getByRole('dialog', { name: 'Change password' })).toBeHidden();

  await userMenu(page, 'Sign out');
  await fill(page, 'Username', 'admin'); await fill(page, 'Password', PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByText('Invalid username or password.')).toBeVisible();
  await fill(page, 'Password', CHANGED);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.locator('details.user summary')).toBeVisible();
});

test('the menus work and a file uploads from a selected device without creating the item first', async ({ page }) => {
  await page.goto('/');
  await fill(page, 'Username', 'admin'); await fill(page, 'Password', CHANGED);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByText('Evaluation')).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'License' })).toHaveCount(0);

  await page.getByText('Help', { exact: true }).click();
  await page.getByRole('menuitem', { name: 'About RungVault' }).click();
  await expect(page.getByRole('dialog', { name: 'About RungVault' })).toBeVisible();
  await page.getByRole('button', { name: 'Close' }).click();

  await page.locator('aside.tree').getByText('PLC-01').click();
  await page.getByRole('button', { name: 'Upload' }).click();
  await page.setInputFiles('input[type=file]', { name: 'Fresh.ACD', mimeType: 'application/octet-stream', buffer: Buffer.from('fresh') });
  await fill(page, 'Comment', 'No item yet'); await ok(page);
  await expect(page.getByRole('cell', { name: 'Fresh.ACD' })).toBeVisible();
  await page.getByRole('tab', { name: 'History' }).click();
  await expect(page.getByText('No item yet')).toBeVisible();
});

test('the update window checks only on request and filters the tree', async ({ page }) => {
  let checks = 0;
  await page.route('**/api/update/check', (route) => {
    checks++;
    return route.fulfill({ json: { current: '0.5.0', latest: '99.0.0', available: true, url: 'https://example.test/r', notes: 'Notes here', publishedAt: null, edition: 'server', applySupported: false, assets: [] } });
  });
  await page.goto('/');
  await fill(page, 'Username', 'admin'); await fill(page, 'Password', CHANGED);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.getByText('Help', { exact: true }).click();
  await page.getByRole('menuitem', { name: 'Check for updates' }).click();
  await expect(page.getByRole('dialog', { name: 'Updates' })).toBeVisible();
  expect(checks).toBe(0); // opening the window contacts nobody
  await page.getByRole('button', { name: 'Check now' }).click();
  await expect(page.getByText('Version 99.0.0 is available.')).toBeVisible();
  await expect(page.getByText('install-linux.sh upgrade')).toBeVisible(); // no self-update here: the command is shown
  await page.getByRole('button', { name: 'Close' }).click();

  await page.getByPlaceholder('Filter…').fill('nomatch-xyz');
  await expect(page.locator('aside.tree').getByText('Customer A')).toHaveCount(0);
  await page.getByPlaceholder('Filter…').fill('plc-01');
  await expect(page.locator('aside.tree').getByText('Customer A')).toBeVisible();
  await expect(page.locator('aside.tree').getByText('PLC-01')).toBeVisible();
});

test('backup status window lists and searches devices', async ({ page }) => {
  await page.goto('/');
  await fill(page, 'Username', 'admin'); await fill(page, 'Password', CHANGED);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.getByText('Tools', { exact: true }).click();
  await page.getByRole('menuitem', { name: 'Backup status and search' }).click();
  await expect(page.getByRole('dialog', { name: 'Backup status and search' })).toContainText('PLC-01');
  await page.getByLabel('Search a device', { exact: false }).fill('10.0.0.10');
  await expect(page.getByRole('dialog', { name: 'Backup status and search' })).toContainText('PLC-01');
  await page.getByRole('button', { name: 'Close' }).click();
});

const signIn = async (page: Page, password: string, code?: string) => {
  await page.goto('/');
  await fill(page, 'Username', 'admin'); await fill(page, 'Password', password);
  await page.getByRole('button', { name: 'Sign in' }).click();
  if (code) { await fill(page, '6-digit code', code); await page.getByRole('button', { name: 'Sign in' }).click(); }
};

test('importing devices from a CSV file checks the file first, then creates them; QR labels list them', async ({ page }) => {
  await signIn(page, CHANGED);
  await page.locator('aside.tree').getByText('Panel P1').click();
  await page.getByText('File', { exact: true }).click();
  await page.getByRole('menuitem', { name: 'Import devices (CSV)' }).click();
  const dialog = page.getByRole('dialog', { name: 'Import devices from a CSV file' });
  await dialog.locator('input[type=file]').setInputFiles({ name: 'bad.csv', mimeType: 'text/csv', buffer: Buffer.from('name,ip\nHMI-01,10.0.0.20\nBAD,300.1.1.1\n') });
  await expect(dialog).toContainText('1 with an error');
  await expect(dialog.getByRole('button', { name: 'Import', exact: true })).toBeDisabled();
  await dialog.locator('input[type=file]').setInputFiles({ name: 'ok.csv', mimeType: 'text/csv', buffer: Buffer.from('name;type;ip\nHMI-01;hmi;10.0.0.20\nDrive-01;drive;10.0.0.10\n') });
  await expect(dialog).toContainText('2 devices in the file');
  await expect(dialog).toContainText('already used in the site'); // 10.0.0.10 belongs to PLC-01
  await dialog.getByRole('button', { name: 'Import', exact: true }).click();
  await expect(dialog).toBeHidden();
  await expect(page.locator('aside.tree').getByText('HMI-01')).toBeVisible();
  await expect(page.locator('aside.tree').getByText('Drive-01')).toBeVisible();

  await page.getByText('File', { exact: true }).click();
  await page.getByRole('menuitem', { name: 'Print QR labels' }).click();
  const labels = page.getByRole('dialog', { name: 'QR labels' });
  await expect(labels.getByRole('img')).toHaveCount(3);
  await page.getByRole('button', { name: 'Close' }).click();
});

test('a device needs only a name: Create now skips the other steps, and an invalid address still stops it', async ({ page }) => {
  await signIn(page, CHANGED);
  await page.locator('aside.tree').getByText('Panel P1').click();
  await page.getByRole('button', { name: 'New device' }).click();
  await expect(page.getByRole('button', { name: 'Create now' })).toBeDisabled(); // no name yet
  await fill(page, 'Name', 'Quick-01');
  await page.getByRole('button', { name: 'Create now' }).click();
  await expect(page.locator('aside.tree').getByText('Quick-01')).toBeVisible();

  await page.getByRole('button', { name: 'New device' }).click();
  await fill(page, 'Name', 'Quick-02');
  await page.getByRole('button', { name: 'Next' }).click(); await page.getByRole('button', { name: 'Next' }).click(); await page.getByRole('button', { name: 'Next' }).click();
  await fill(page, 'IP address', '10.0.0.999');
  await page.getByRole('button', { name: 'Create now' }).click();
  await expect(page.getByRole('alert')).toContainText('IP address is not valid');
  await page.getByRole('button', { name: 'Cancel' }).click();
});

test('the documentation opens inside the application, searches, follows links and loads nothing from outside', async ({ page }) => {
  const outside: string[] = [];
  page.on('request', (r) => { if (!r.url().startsWith('http://127.0.0.1')) outside.push(r.url()); });
  await signIn(page, CHANGED);
  await page.getByText('Help', { exact: true }).click();
  await page.getByRole('menuitem', { name: 'Documentation' }).click();
  const docs = page.getByRole('dialog', { name: 'Documentation' });
  await expect(docs.getByRole('heading', { name: 'RungVault wiki' })).toBeVisible();
  await docs.locator('.doc a[data-doc="User-guide"]').first().click(); // a link between two pages stays in the window
  await expect(docs.getByRole('heading', { name: 'User guide', level: 1 })).toBeVisible();
  await expect(docs.locator('.doc img').first()).toBeVisible();
  await docs.getByLabel('Search the documentation').fill('LDAP');
  await docs.getByRole('button', { name: 'Security' }).click();
  await expect(docs.getByRole('heading', { name: 'Directory sign-in (LDAP / Active Directory)' })).toBeVisible();
  await docs.getByRole('button', { name: 'Close' }).click();
  expect(outside).toEqual([]);
});

test('the compliance window lists what is missing and opens the device', async ({ page }) => {
  await signIn(page, CHANGED);
  await page.getByText('Tools', { exact: true }).click();
  await page.getByRole('menuitem', { name: 'Compliance' }).click();
  const d = page.getByRole('dialog', { name: 'Compliance' });
  await expect(d).toContainText('PLC-01');
  await expect(d).toContainText('No serial number');
  await d.getByRole('button', { name: 'PLC-01' }).click();
  await expect(page.getByRole('dialog', { name: 'Compliance' })).toHaveCount(0);
});

test('the application can be installed and its shell opens without a network, while the API is never cached', async ({ page, context }) => {
  await page.goto('/');
  await expect(page.locator('link[rel="manifest"]')).toHaveAttribute('href', '/manifest.webmanifest');
  const manifest = await (await page.request.get('/manifest.webmanifest')).json();
  expect(manifest.name).toBe('RungVault');
  expect(manifest.display).toBe('standalone');
  for (const icon of manifest.icons) expect((await page.request.get(icon.src)).ok()).toBe(true);
  await page.evaluate(() => navigator.serviceWorker.ready);
  await page.reload(); // now controlled by the worker
  await expect.poll(() => page.evaluate(() => !!navigator.serviceWorker.controller)).toBe(true);
  const cached = await page.evaluate(async () => { const out: string[] = []; for (const k of await caches.keys()) for (const r of await (await caches.open(k)).keys()) out.push(new URL(r.url).pathname); return out; });
  expect(cached.some((u) => u.startsWith('/api/'))).toBe(false);
  expect(cached).toContain('/');
  await context.setOffline(true);
  await page.reload();
  await expect(page.getByRole('button', { name: 'Sign in' })).toBeVisible(); // the page opens from the stored shell
  await context.setOffline(false);
});

test('two-step verification: enrolling makes the next sign-in ask for a code', async ({ page }) => {
  const { createHmac } = await import('node:crypto');
  const totp = (secret: string, offset = 0) => {
    const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'; let bits = 0, value = 0; const bytes: number[] = [];
    for (const ch of secret) { value = (value << 5) | alphabet.indexOf(ch); bits += 5; if (bits >= 8) { bytes.push((value >>> (bits - 8)) & 255); bits -= 8; } }
    const counter = Buffer.alloc(8); counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30000) + offset));
    const h = createHmac('sha1', Buffer.from(bytes)).update(counter).digest(); const o = h[h.length - 1] & 15;
    const n = ((h[o] & 0x7f) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
    return String(n % 1_000_000).padStart(6, '0');
  };
  await signIn(page, CHANGED);
  await userMenu(page, 'Two-step');
  await page.getByRole('button', { name: 'Turn on' }).click();
  const secret = (await page.locator('code').first().innerText()).trim();
  await fill(page, '6-digit code', totp(secret));
  await page.getByRole('button', { name: 'Confirm and turn on' }).click();
  await expect(page.getByText('Two-step verification is on')).toBeVisible();
  await page.getByRole('button', { name: 'Close' }).click();
  await userMenu(page, 'Sign out');

  await signIn(page, CHANGED); // password only: the form now asks for the code
  await expect(page.getByLabel('6-digit code')).toBeVisible();
  await fill(page, '6-digit code', totp(secret, 1)); // the next step: the enrolment code is already spent
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.locator('details.user summary')).toBeVisible();
});
