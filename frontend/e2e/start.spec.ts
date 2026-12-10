import { test, expect } from '@playwright/test';

test('Start nodes launch separate flows and persist recurring triggers', async ({ page, request }) => {
  const headers = { 'X-SimBridge-Session': 'integration-test-session' };
  const getWorkflow = async () => (await request.get('/api/workflow', { headers })).json();
  const original = await getWorkflow();
  const document = structuredClone(original);
  document.name = 'Scheduled branch test';
  document.components = ['first', 'second'].flatMap(id => [
    { id, name: `${id} Start`, type: 'start', enabled: true, settings: { recurring: false, interval_minutes: 10 } },
    { id: `${id}-debug`, name: `${id} branch`, type: 'debug', enabled: true, settings: { message: `${id} executed` } },
  ]);
  document.graph.nodes = document.components.map((c: { id: string; type: string }, index: number) => ({
    id: c.id, connectorId: c.id, x: index % 2 * 430, y: Math.floor(index / 2) * 460,
    actions: [{ action: c.type === 'start' ? 'start_flow' : 'debug_print', enabled: true }],
  }));
  document.graph.connections = ['first', 'second'].map(id => ({ sourceNodeId: id, targetNodeId: `${id}-debug`, condition: 'always' }));
  expect((await request.put('/api/workflow', { headers, data: document })).ok()).toBeTruthy();
  try {
    await page.goto('/#session=integration-test-session');
    await expect(page.getByRole('button', { name: 'Run workflow', exact: true })).toHaveCount(0);
    const first = page.locator('.component-card').filter({ hasText: 'first Start' });
    await expect(first.locator('.react-flow__handle-left')).toHaveCount(0);
    await first.getByRole('button', { name: 'Start flow from first Start' }).click();
    await expect(page.locator('.inspector')).toHaveCount(0);
    await expect(page.locator('.run-log .badge')).toHaveText('completed');
    await first.locator('.component-title').click();
    await expect(page.locator('.inspector h2')).toHaveText('first Start');
    const run = await (await request.get('/api/runs/current', { headers })).json();
    expect(run.plannedNodeIds).toEqual(['first', 'first-debug']);
    await page.getByRole('button', { name: 'Hide run output' }).click();
    const settings = page.getByRole('complementary', { name: 'Start settings' });
    await settings.getByRole('checkbox', { name: 'Enable recurring starts' }).check();
    await settings.getByLabel('Repeat every').fill('10');
    await page.getByRole('button', { name: 'Save', exact: true }).click();
    await expect(page.getByRole('status')).toContainText('saved');
    await page.reload();
    await first.locator('.component-title').click();
    await expect(settings.getByRole('checkbox', { name: 'Enable recurring starts' })).toBeChecked();
    await expect(settings.getByLabel('Repeat every')).toHaveValue('10');
    await page.screenshot({ path: 'test-results/start-nodes.png', fullPage: true });
    await page.locator('.component-card').filter({ hasText: 'second Start' }).getByRole('button', { name: 'Start flow from second Start' }).click();
    await expect(page.locator('.run-log .badge')).toHaveText('completed');
    const second = await (await request.get('/api/runs/current', { headers })).json();
    expect(second.plannedNodeIds).toEqual(['second', 'second-debug']);
    await page.getByRole('button', { name: 'Logs', exact: true }).click();
    const history = page.getByRole('region', { name: 'Run history' });

    const latest = history.locator('details').filter({ hasText: 'Scheduled branch test' }).first();
    await latest.locator('summary').click();
    await expect(latest).toContainText('Manual · second Start');
    await history.getByRole('button', { name: 'Run history settings' }).click();
    await expect(page.getByRole('checkbox', { name: 'Keep record previews for this session' })).not.toBeChecked();
    await page.getByRole('button', { name: 'Clear history', exact: true }).click();
    await page.getByRole('dialog', { name: 'Clear run history?' }).getByRole('button', { name: 'Clear history', exact: true }).click();
    await expect(page.getByRole('button', { name: 'Clear history', exact: true })).toBeDisabled();
  } finally {
    const current = await getWorkflow();
    expect((await request.put('/api/workflow', { headers, data: { ...original, revision: current.revision } })).ok()).toBeTruthy();
  }
});
