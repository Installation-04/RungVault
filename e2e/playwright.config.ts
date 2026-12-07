import { defineConfig } from '@playwright/test';

// Runs against a server that is already started (see the e2e job in .github/workflows/ci.yml and docs/wiki/Development.md).
// One worker, in order: the tests build on each other's data.
export default defineConfig({
  testDir: './tests',
  workers: 1,
  fullyParallel: false,
  retries: 0,
  timeout: 30_000,
  reporter: [['list']],
  use: {
    baseURL: process.env.RV_E2E_URL ?? 'http://127.0.0.1:5080',
    locale: 'en-US',
    trace: 'off',
    screenshot: 'only-on-failure',
    // Set CHROMIUM_PATH to use an already installed browser instead of Playwright's own download.
    launchOptions: process.env.CHROMIUM_PATH ? { executablePath: process.env.CHROMIUM_PATH, args: ['--no-sandbox'] } : {},
  },
});
