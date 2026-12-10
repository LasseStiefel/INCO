import { test, expect } from '@playwright/test';

test('workflow tables stay in memory until an explicit Save Data node', async ({ page, request }) => {
  await page.goto('/#session=integration-test-session');
  await expect(page.locator('.component-card')).toHaveCount(3);
  const source = page.locator('.component-card').filter({ has: page.locator('.component-title strong', { hasText: /^Orders$/ }) });
  await source.locator('.component-title').click();
  await expect(page.locator('.inspector').getByRole('button', { name: 'Test node', exact: true })).toBeVisible();
  await expect(page.locator('.inspector .output-destination')).toHaveCount(0);
  const save = page.locator('.react-flow__node[data-id="save-node"] .component-card');
  await save.locator('.component-title').click();
  await expect(page.locator('.inspector .output-destination')).toBeVisible();
  await expect(page.locator('.inspector')).not.toContainText('Workflow input');
  await page.screenshot({ path: 'test-results/memory-save-inspector.png', fullPage: true });
  await page.getByRole('button', { name: 'Close inspector', exact: true }).click();
  await page.getByRole('button', { name: 'Start flow from Start', exact: true }).press('Enter');
  await expect(source.locator('.live-status')).toHaveText('completed');
  await expect(save.locator('.live-status')).toHaveText('completed');
  const headers = { 'X-SimBridge-Session': 'integration-test-session' };
  const preview = await (await request.get('/api/data/content?name=orders.json', { headers })).json();
  expect(preview.table).toEqual([{ Order: 'A123' }]);
  await page.screenshot({ path: 'test-results/memory-flow-completed.png', fullPage: true });
});
