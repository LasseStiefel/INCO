import { test, expect } from '@playwright/test';

test.describe.configure({ mode: 'serial' });

test('component deletion uses an accessible application dialog', async ({ page }) => {
  await page.goto('/#session=integration-test-session');
  page.on('dialog', () => { throw new Error('Unexpected browser dialog'); });
  await page.locator('.component-title').click();
  await page.getByRole('button', { name: 'Delete', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toBeVisible();
  await expect(dialog.getByRole('button', { name: 'Cancel', exact: true })).toBeFocused();
  await page.screenshot({ path: 'test-results/confirmation-light.png' });
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
  await expect(page.locator('.component-card')).toHaveCount(1);
  await page.keyboard.press('Delete');
  await expect(dialog).toBeVisible();
  await dialog.getByRole('button', { name: 'Delete component', exact: true }).click();
  await expect(page.locator('.component-card')).toHaveCount(0);
  await page.getByRole('button', { name: 'Undo (Ctrl+Z)', exact: true }).click();
  await expect(page.locator('.component-card')).toHaveCount(1);
  await page.getByRole('button', { name: 'Dark', exact: true }).click();
  await page.locator('.component-title').click();
  await page.getByRole('button', { name: 'Delete', exact: true }).click();
  await expect(dialog).toBeVisible();
  await page.screenshot({ path: 'test-results/confirmation-dark.png' });
  await page.keyboard.press('Escape');
});

test('SQL profiles show database-specific fields and survive save', async ({ page }) => {
  await page.goto('/#session=integration-test-session');
  await page.getByRole('button', { name: /SQL Query Query a database/ }).click();
  await expect(page.getByLabel('SQLite database file')).toBeVisible();
  await page.getByLabel('Database type', { exact: true }).selectOption('postgresql');
  await expect(page.getByLabel('Host', { exact: true })).toBeVisible();
  await expect(page.getByLabel('SQLite database file')).toHaveCount(0);
  await page.getByLabel('Profile name', { exact: true }).fill('Reporting');
  await page.getByLabel('Database', { exact: true }).fill('reporting');
  await page.getByLabel('Username', { exact: true }).fill('reader');
  await page.getByLabel('SQL query').fill('SELECT 1 AS example');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByRole('status')).toContainText('saved');
  await page.reload();
  await page.locator('.component-card').filter({ hasText: 'SQL Query' }).locator('.component-title').click();
  await expect(page.getByLabel('Profile name', { exact: true })).toHaveValue('Reporting');
  await page.getByLabel('Database type', { exact: true }).selectOption('sqlserver');
  await page.getByLabel('Windows authentication').check();
  await expect(page.getByLabel('Username', { exact: true })).toHaveCount(0);
});

test('Debug breakpoint waits for manual resume', async ({ page }) => {
  await page.goto('/#session=integration-test-session');
  await page.getByRole('button', { name: /Debug Print messages/ }).click();
  await page.getByLabel('Manual breakpoint', { exact: true }).check();
  await page.getByRole('button', { name: 'Run component', exact: true }).click();
  await expect(page.locator('.run-log').getByRole('button', { name: /^Resume / })).toBeVisible();
  await expect(page.locator('.run-log .badge')).toHaveText('running');
  await page.locator('.run-log').getByRole('button', { name: /^Resume / }).click();
  await expect(page.locator('.run-log .badge')).toHaveText('completed');
  await expect(page.locator('.run-log')).toContainText('Breakpoint resumed.');
});

test.beforeEach(async ({ request }) => {
  const headers = { 'X-SimBridge-Session': 'integration-test-session' };
  const response = await request.get('/api/workflow', { headers });
  const document = await response.json();
  document.components = document.components.filter((c: { id: string }) => c.id === 'excel-1');
  document.components[0].name = 'MES orders';
  document.graph.nodes = document.graph.nodes.filter((n: { id: string }) => n.id === 'node-1');
  document.graph.connections = [];
  const saved = await request.put('/api/workflow', { headers, data: document });
  expect(saved.ok()).toBeTruthy();
});

test('configure, save, execute, inspect, duplicate and undo through the new UI', async ({
  page,
}) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await page.goto('/#session=integration-test-session');
  await expect(page.getByRole('group', { name: 'Workflow controls' })).toBeVisible();
  await expect(page.locator('.component-card')).toHaveCount(1);
  await page.locator('.component-title').click();
  await expect(page.locator('.inspector')).toBeVisible();
  await page.locator('.inspector').getByLabel('Name', { exact: true }).fill('MES orders');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByRole('status')).toContainText('Workflow saved');
  await page.getByRole('button', { name: 'Run workflow', exact: true }).click();
  await expect(page.locator('.run-log .badge')).toHaveText('completed');
  await expect(page.locator('.component-bottom')).toContainText('completed');
  await page.getByRole('button', { name: 'Data', exact: true }).click();
  await page.getByRole('button', { name: /^orders.json/ }).click();
  const filePreview = page.locator('.file-preview');
  await expect(filePreview.getByRole('table', { name: 'File table' })).toContainText('A123');
  await filePreview.getByRole('button', { name: 'View JSON' }).click();
  await expect(filePreview.locator('pre')).toContainText('"table"');
  await page.getByRole('button', { name: 'Settings', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Settings' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Python Environment' })).toBeVisible();
  await page.getByRole('button', { name: 'System variables' }).click();
  await expect(page.getByRole('heading', { name: 'System Variables' })).toBeVisible();
  await page.getByRole('button', { name: 'Workflow', exact: true }).click();
  await page.getByRole('button', { name: 'Duplicate', exact: true }).click();
  await expect(page.locator('.component-card')).toHaveCount(2);
  await expect(page.getByRole('button', { name: 'Validate', exact: true })).toHaveCount(0);
  await page.getByRole('button', { name: 'Undo (Ctrl+Z)', exact: true }).click();
  await expect(page.locator('.component-card')).toHaveCount(1);
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByRole('status')).toContainText('Workflow saved');
  await page.reload();
  await expect(page.locator('.component-title')).toContainText('MES orders');
  await page.getByRole('textbox', { name: 'Search components' }).fill('no-such-component');
  await expect(page.getByText('No components found.')).toBeVisible();
  await page.getByRole('textbox', { name: 'Search components' }).fill('');
  await page.screenshot({ path: 'test-results/workspace.png' });
  await page.setViewportSize({ width: 1100, height: 760 });
  await page.locator('.component-title').click();
  await expect(page.locator('.inspector')).toBeVisible();
  await page.waitForTimeout(400);
  await page.screenshot({ path: 'test-results/workspace-compact.png' });
  expect(errors).toEqual([]);
});

test('connect components and run a disconnected component independently', async ({ page }) => {
  await page.goto('/#session=integration-test-session');
  const canvas = page.locator('.canvas');
  const bounds = (await canvas.boundingBox())!;
  const orders = (await page.locator('.component-card').boundingBox())!;
  await page.getByRole('button', { name: /Azure Data Explorer Query/ }).dragTo(canvas, {
    targetPosition: { x: orders.x - bounds.x, y: orders.y + orders.height + 36 - bounds.y },
  });
  await expect(page.locator('.component-card')).toHaveCount(2);
  await page.getByRole('button', { name: 'Close inspector', exact: true }).click();
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
  const source = page
    .locator('.react-flow__node')
    .filter({ hasText: 'MES orders' })
    .locator('.react-flow__handle-right');
  const target = page
    .locator('.react-flow__node')
    .filter({ hasText: 'Azure Data Explorer' })
    .locator('.react-flow__handle-left');
  // The visible dot and its hit area extend past the zero-width edge anchor.
  const from = (await source.boundingBox())!;
  const to = (await target.boundingBox())!;
  await page.mouse.move(from.x + 4, from.y + from.height / 2);
  await page.mouse.down();
  await page.mouse.move(to.x - 4, to.y + to.height / 2, { steps: 12 });
  await page.mouse.up();
  await expect(page.locator('.react-flow__edge')).toHaveCount(1);
  await page.locator('.react-flow__edge-interaction').dispatchEvent('click');
  await page.getByLabel('Connection condition').selectOption('has_records');
  await expect(page.locator('.react-flow__edge')).toContainText('Has rows');
  await page.getByRole('button', { name: 'Undo (Ctrl+Z)', exact: true }).click();
  await expect(page.locator('.react-flow__edge')).toHaveCount(1);
  await page.getByRole('button', { name: 'Undo (Ctrl+Z)', exact: true }).click();
  await expect(page.locator('.react-flow__edge')).toHaveCount(0);
  await page
    .locator('.component-card')
    .filter({ hasText: 'MES orders' })
    .locator('.component-title')
    .click();
  const started = page.waitForResponse(
    (response) => response.url().endsWith('/api/runs') && response.request().method() === 'POST',
  );
  await page.getByRole('button', { name: 'Test node', exact: true }).click();
  const newRun = await (await started).json();
  await expect(page.locator('.run-log')).toContainText(newRun.id.slice(0, 8));
  await expect(page.locator('.run-log .badge')).toHaveText('completed');
  await page.getByRole('button', { name: 'Hide run output', exact: true }).click();
  await expect(page.getByRole('button', { name: /HTTP File Service/ })).toHaveCount(0);
  await page.getByRole('button', { name: 'Fit', exact: true }).click();
  await page.waitForTimeout(400);
  await page.screenshot({ path: 'test-results/workspace-components.png' });
});
