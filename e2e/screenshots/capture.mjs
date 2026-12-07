// Takes the screenshots used by the wiki (docs/wiki/images) from a running server with an EMPTY data folder.
// It creates generic, fictitious demo data through the API, then drives the real interface.
//   RV_E2E_URL=http://127.0.0.1:5080 node screenshots/capture.mjs ../docs/wiki/images
import { chromium } from '@playwright/test';
import { mkdirSync } from 'node:fs';

const BASE = process.env.RV_E2E_URL ?? 'http://127.0.0.1:5080';
const OUT = process.argv[2] ?? '../docs/wiki/images';
const PASSWORD = 'correct-horse-battery';
mkdirSync(OUT, { recursive: true });

const browser = await chromium.launch(process.env.CHROMIUM_PATH ? { executablePath: process.env.CHROMIUM_PATH, args: ['--no-sandbox'] } : {});
const ctx = await browser.newContext({ baseURL: BASE, viewport: { width: 1280, height: 780 }, locale: 'en-US' });
const page = await ctx.newPage();
const api = ctx.request;
const shot = (name, p = page) => p.screenshot({ path: `${OUT}/${name}.png` });
const post = async (path, data) => { const r = await api.post(`/api${path}`, { data }); if (!r.ok()) throw new Error(`${path}: ${r.status()} ${await r.text()}`); return r.status() === 204 ? null : r.json().catch(() => null); };
const upload = async (item, file, comment, text) => {
  const r = await api.post(`/api/items/${item}/versions`, { data: Buffer.from(text), headers: { 'X-File-Name': file, 'X-Comment': encodeURIComponent(comment) } });
  if (!r.ok()) throw new Error(`upload ${file}: ${r.status()} ${await r.text()}`);
  return (await r.json()).id;
};
const fill = (label, v) => page.getByLabel(label, { exact: false }).first().fill(v);

// ---- 1. First run (before any account exists) ----
await page.goto('/');
await page.getByText('Create the administrator account').waitFor();
await shot('01-first-run');
await fill('Username', 'admin'); await fill('Display name', 'Site Admin'); await fill('Password', PASSWORD);
await page.getByRole('button', { name: 'Sign in' }).click();
await page.getByRole('button', { name: 'New customer' }).waitFor();

// ---- 2. Demo data (generic and fictitious) ----
const idOf = async (path, data) => (await post(path, data)).id;
const a = await idOf('/clients', { name: 'Customer A' });
const b = await idOf('/clients', { name: 'Customer B' });
const plant1 = await idOf(`/clients/${a}/sites`, { name: 'Plant 1' });
await idOf(`/clients/${a}/sites`, { name: 'Warehouse' });
const plant2 = await idOf(`/clients/${b}/sites`, { name: 'Plant 2' });
const zone = await idOf(`/sites/${plant1}/zones`, { name: 'Packaging' });
const p1 = await idOf(`/sites/${plant1}/panels`, { name: 'Panel P1', zoneId: zone });
const p2 = await idOf(`/sites/${plant1}/panels`, { name: 'Panel P2', zoneId: zone });
await idOf(`/sites/${plant2}/panels`, { name: 'Panel Q1' });
const plc = await idOf(`/panels/${p1}/equipment`, { name: 'PLC-01', type: 'plc', manufacturer: 'Acme', model: 'AC-500', catalogNumber: 'AC-500-CPU', serialNumber: 'SN-0001', firmware: '4.2', ipAddress: '192.0.2.10', subnetMask: '255.255.255.0', gateway: '192.0.2.1', vlan: '10', requiredSoftware: 'Acme Studio', requiredSoftwareVersion: '4.2', notes: 'Main line controller' });
const hmi = await idOf(`/panels/${p1}/equipment`, { name: 'HMI-01', type: 'hmi', manufacturer: 'Acme', model: 'AH-10', ipAddress: '192.0.2.11' });
await idOf(`/panels/${p2}/equipment`, { name: 'Drive-01', type: 'drive', manufacturer: 'Acme', model: 'AD-75' });
await idOf(`/panels/${p2}/equipment`, { name: 'Switch-01', type: 'managed_switch', manufacturer: 'Acme', model: 'AS-24', ipAddress: '192.0.2.20' });

const prog = await idOf(`/equipment/${plc}/items`, { name: 'Line1.L5K' });
const v1 = await upload(prog, 'Line1.L5K', 'Initial backup', 'PROGRAM Line1\n  TIMER T1 PRESET 1000\n  OUTPUT Q1 = START AND NOT STOP\nEND\n');
const v2 = await upload(prog, 'Line1.L5K', 'Raise the T1 preset after commissioning', 'PROGRAM Line1\n  TIMER T1 PRESET 1500\n  OUTPUT Q1 = START AND NOT STOP\nEND\n');
const v3 = await upload(prog, 'Line1.L5K', 'Add the emergency stop interlock', 'PROGRAM Line1\n  TIMER T1 PRESET 1500\n  OUTPUT Q1 = START AND NOT STOP AND NOT ESTOP\n  ALARM A1 = ESTOP\nEND\n');
const proj = await idOf(`/equipment/${hmi}/items`, { name: 'Panel1.mer' });
await upload(proj, 'Panel1.mer', 'Initial backup', 'binary-like content 0123456789');
await post(`/versions/${v1}/state`, { state: 'InReview' }); await post(`/versions/${v1}/state`, { state: 'Validated' }); await post(`/versions/${v1}/state`, { state: 'Production' });
await post(`/versions/${v3}/state`, { state: 'InReview' });
await post(`/versions/${v3}/comments`, { text: 'Please confirm the stop input is wired normally closed.' });

await post('/users', { username: 'tech1', displayName: 'Technician One', password: PASSWORD, role: 'Technician', clientIds: [a] });
await post('/users', { username: 'eng1', displayName: 'Engineer One', password: PASSWORD, role: 'Engineering', clientIds: [a] });
await post('/users', { username: 'viewer1', displayName: 'Viewer One', password: PASSWORD, role: 'ReadOnly', clientIds: [a, b] });
await api.post('/api/backup-schedule'.replace('POST', ''), { data: {} }).catch(() => {});
await api.put('/api/backup-schedule', { data: { enabled: true, timeOfDay: '02:00', keep: 14 } });
await post('/backups', { password: null });

// A handover to the technician, and a check-out by the administrator on the HMI project.
const recips = await (await api.get(`/api/equipment/${plc}/recipients`)).json();
const tech = recips.find((r) => r.username === 'tech1' || r.displayName === 'Technician One');
if (tech) await post(`/equipment/${plc}/handovers`, { toUserId: tech.id, note: 'Commissioning done. Check the T1 preset on site before the next shift.', versionIds: [v3], attachmentIds: [] });
await post(`/items/${proj}/checkout`, {});

// ---- 3. The interface ----
await page.reload();
await page.getByText('Customer A').click();
await page.getByText('Plant 1').click();
await page.getByText('Panel P1').click();
await page.getByText('PLC-01').click();
await page.getByRole('cell', { name: 'Line1.L5K' }).click();
await page.getByRole('tab', { name: 'History' }).click();
await page.waitForTimeout(400);
await shot('02-main-history');
await page.getByRole('tab', { name: 'Details' }).click(); await page.waitForTimeout(300); await shot('03-details');
await page.getByRole('tab', { name: 'Audit' }).click(); await page.waitForTimeout(300); await shot('04-item-audit');
await page.getByRole('tab', { name: 'History' }).click();


const closeDialog = async () => { const d = page.locator('[role=dialog]').last(); await d.getByRole('button', { name: /^(Close|OK|Cancel)$/ }).last().click({ timeout: 3000 }).catch(() => page.keyboard.press('Escape')); await page.waitForTimeout(250); };
const tool = async (name, file, wait = 500) => { await page.getByRole('button', { name }).first().click(); await page.waitForTimeout(wait); await shot(file); await closeDialog(); };

// Documents tab with a photo (a generated placeholder image, not a real photo).
const ph = await ctx.newPage();
await ph.setViewportSize({ width: 480, height: 320 });
await ph.setContent('<body style="margin:0;background:linear-gradient(135deg,#556,#99a);font:600 22px sans-serif;color:#fff;display:flex;align-items:center;justify-content:center;height:100vh">Panel P1 (placeholder photo)</body>');
const png = await ph.screenshot(); await ph.close();
const up = await api.post(`/api/equipment/${plc}/attachments`, { data: png, headers: { 'X-File-Name': 'panel-p1-front.png' } });
if (!up.ok()) throw new Error('attachment ' + up.status());
await page.getByRole('tab', { name: 'Documents' }).click(); await page.waitForTimeout(600); await shot('05-documents');
await page.getByRole('tab', { name: 'History' }).click();

// Comments, comparison.
await page.getByRole('row', { name: /v3/ }).getByText('Comments').click(); await page.waitForTimeout(400); await shot('06-comments'); await closeDialog();
await page.getByRole('row', { name: /v3/ }).getByText('Compare').click(); await page.waitForTimeout(400);
const sel = page.locator('[role=dialog] select'); const optOf = (n, label) => sel.nth(n).locator('option', { hasText: label }).first().getAttribute('value');
await sel.nth(0).selectOption(await optOf(0, 'v2')); await sel.nth(1).selectOption(await optOf(1, 'v3'));
await page.locator('[role=dialog]').getByRole('button', { name: 'Compare' }).click(); await page.waitForTimeout(500); await shot('07-compare'); await closeDialog();

// Handover dialog (device selected), lock on the HMI project.
await page.getByRole('button', { name: 'Hand over…' }).click(); await page.waitForTimeout(500);
await page.locator('[role=dialog] select').first().selectOption({ label: 'Technician One' });
await page.locator('[role=dialog] textarea').fill('Commissioning done. Check the T1 preset on site before the next shift.');
await shot('08-handover'); await closeDialog();
await page.getByText('HMI-01').click(); await page.getByRole('cell', { name: 'Panel1.mer' }).click(); await page.waitForTimeout(400); await shot('09-checked-out');
await page.getByText('PLC-01').click(); await page.getByRole('cell', { name: 'Line1.L5K' }).click();

// Administration dialogs.
await tool('Users', '10-users');
await tool('Backups', '11-backups', 700);
await tool('Audit', '12-audit', 700);
await tool('Connection', '13-connection');
await tool('Package', '14-package');
await tool('Password', '15-password');

// The same screen in French, then in the dark theme.
await page.getByLabel('Language').selectOption('fr-CA'); await page.waitForTimeout(400); await shot('17-main-fr');
await page.getByLabel('Langue').selectOption('en');
await page.getByRole('button', { name: 'theme' }).click(); await page.waitForTimeout(300); await shot('18-main-dark');
await page.getByRole('button', { name: 'theme' }).click();

// What a technician sees: a handover and a review request waiting, and only the customer assigned to them.
const t = await browser.newContext({ baseURL: BASE, viewport: { width: 1280, height: 780 }, locale: 'en-US' });
const tp = await t.newPage();
await tp.goto('/');
await tp.getByLabel('Username').fill('tech1'); await tp.getByLabel('Password').fill(PASSWORD);
await tp.getByRole('button', { name: 'Sign in' }).click();
await tp.getByRole('button', { name: 'New customer' }).waitFor();
await tp.getByRole('button', { name: /Notifications/ }).click(); await tp.waitForTimeout(600); await shot('19-notifications-technician', tp);

console.log('screens done');
await browser.close();
