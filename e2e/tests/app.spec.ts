import { expect, test, type Page } from '@playwright/test';
import { readFileSync } from 'node:fs';

const PASSWORD = 'correct-horse-battery';
const CHANGED = 'a-different-long-password';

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
  await page.getByText('Customer A').click();
  await page.getByRole('button', { name: 'New site' }).click(); await fill(page, 'Name', 'Plant 1'); await ok(page);
  await page.getByText('Plant 1').click();
  await page.getByRole('button', { name: 'New panel' }).click(); await fill(page, 'Name', 'Panel P1'); await ok(page);
  await page.getByText('Panel P1').click();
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
  await page.getByText('PLC-01').click();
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
  await expect(page.getByRole('button', { name: 'Fermer la session' })).toBeVisible();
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
  await page.getByRole('button', { name: 'Password', exact: true }).click();
  await fill(page, 'Current password', PASSWORD);
  await page.getByLabel('New password (at least', { exact: false }).fill(CHANGED);
  await page.getByLabel('New password again').fill(CHANGED);
  await ok(page);
  await expect(page.getByRole('dialog', { name: 'Change password' })).toBeHidden();

  await page.getByRole('button', { name: 'Sign out' }).click();
  await fill(page, 'Username', 'admin'); await fill(page, 'Password', PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByText('Invalid username or password.')).toBeVisible();
  await fill(page, 'Password', CHANGED);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible();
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

  await page.getByText('PLC-01').click();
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
  await expect(page.getByText('Customer A')).toHaveCount(0);
  await page.getByPlaceholder('Filter…').fill('plc-01');
  await expect(page.getByText('Customer A')).toBeVisible();
  await expect(page.getByText('PLC-01')).toBeVisible();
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
