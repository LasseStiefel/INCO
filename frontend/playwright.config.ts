import { defineConfig } from '@playwright/test';
export default defineConfig({
  testDir: './e2e',
  fullyParallel: false,
  workers: 1,
  timeout: 30000,
  webServer: process.env.INCO_BROWSER_FIXTURE === '1' ? {
    command: 'dotnet run --project tests/IntegrationTests -- --serve',
    cwd: '..',
    url: 'http://127.0.0.1:5178',
    timeout: 180000,
  } : undefined,
  use: {
    baseURL: 'http://127.0.0.1:5178',
    channel: process.env.INCO_TEST_BROWSER ?? 'msedge',
    viewport: { width: 1500, height: 950 },
    screenshot: 'only-on-failure',
  },
});
