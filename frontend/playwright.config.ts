import { defineConfig } from '@playwright/test';

// Dung trinh duyet co san tren may (channel), KHONG `playwright install` (quy tac 1 va 3).
// Chay o Buoc 3b. E2E_CHANNEL=chrome de do lai B15 tren Chrome.
export default defineConfig({
  testDir: './e2e',
  outputDir: '../.tmp/e2e-results',
  workers: 1,
  fullyParallel: false,
  retries: 0,
  timeout: 240_000,
  reporter: 'list',
  use: {
    baseURL: 'http://localhost:5173',
    channel: process.env['E2E_CHANNEL'] ?? 'msedge',
    trace: 'off',
    video: 'off',
    screenshot: 'only-on-failure',
  },
});
