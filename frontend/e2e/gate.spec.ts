import { test, expect } from '@playwright/test';

test('configure Gate conditions, preview, persist and control downstream execution', async ({ page, request }) => {
  const headers = { 'X-SimBridge-Session': 'integration-test-session' };
  const document = await (await request.get('/api/workflow', { headers })).json();
  document.components = [
    { id: 'start', name: 'Start', type: 'start', enabled: true, settings: { recurring: false, interval_minutes: 10 } },
    { id: 'after', name: 'After gate', type: 'debug', enabled: true, settings: { message: 'Gate allowed this branch' } },
  ];
  document.graph.nodes = document.components.map((c: { id: string; type: string }, index: number) => ({
    id: c.id, connectorId: c.id, x: index * 700, y: 100,
    actions: [{ action: c.type === 'start' ? 'start_flow' : 'debug_print', enabled: true }],
  }));
  document.graph.connections = [{ sourceNodeId: 'start', targetNodeId: 'after', condition: 'always' }];
  expect((await request.put('/api/workflow', { headers, data: document })).ok()).toBeTruthy();
  await page.goto('/#session=integration-test-session');
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.getByRole('textbox', { name: 'Search components' }).fill('gate');
  await page.getByRole('button', { name: /Gate Open a branch/ }).click();
  const inspector = page.locator('.inspector');
  let condition = inspector.getByRole('group', { name: 'Condition 1', exact: true });
  await condition.getByLabel('Left data file').fill('gate-a.json');
  await condition.getByLabel('Left column').fill('Qty');
  await condition.getByLabel('Compare values as').selectOption('number');
  await condition.getByRole('combobox', { name: 'Condition', exact: true }).selectOption('greater_than');
  await condition.getByLabel('Expected value').fill('9');
  await inspector.getByRole('button', { name: 'Check now' }).click();
  await expect(inspector.getByRole('status')).toContainText('Open — flow can continue');
  await inspector.getByRole('button', { name: 'Add condition' }).click();
  const second = inspector.getByRole('group', { name: 'Condition 2', exact: true });
  await second.getByRole('combobox', { name: 'Compare', exact: true }).selectOption('table');
  await second.getByLabel('Left data file').fill('gate-a.json');
  await second.getByLabel('Right data file').fill('gate-b.json');
  await second.getByLabel('Ignore row order').check();
  await inspector.getByRole('button', { name: 'Check now' }).click();
  await expect(inspector.getByRole('status')).toContainText('Open — flow can continue');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.locator('.draft-badge')).toHaveText('Saved');

  const saved = await (await request.get('/api/workflow', { headers })).json();
  const gate = saved.components.find((c: { type: string }) => c.type === 'gate');
  expect(gate.settings.conditions).toHaveLength(2);
  const gateNode = saved.graph.nodes.find((n: { connectorId: string }) => n.connectorId === gate.id);
  gateNode.x = 350; gateNode.y = 100;
  saved.graph.connections = [
    { sourceNodeId: 'start', targetNodeId: gateNode.id, condition: 'always' },
    { sourceNodeId: gateNode.id, targetNodeId: 'after', condition: 'always' },
  ];
  const connected = await (await request.put('/api/workflow', { headers, data: saved })).json();
  expect(connected.diagnostics).toEqual([]);
  await page.reload();
  await page.locator('.component-title').filter({ has: page.getByText('Gate', { exact: true }) }).click();
  condition = inspector.getByRole('group', { name: 'Condition 1', exact: true });
  await expect(condition.getByLabel('Expected value')).toHaveValue('9');
  await expect(inspector.getByLabel('Ignore row order')).toBeChecked();
  await condition.getByLabel('Left data file').scrollIntoViewIfNeeded();
  await page.screenshot({ path: 'test-results/gate-editor.png', fullPage: true });
  await condition.getByLabel('Expected value').fill('100');
  await inspector.getByRole('button', { name: 'Check now' }).click();
  await expect(inspector.getByRole('status')).toContainText('Closed — branch will be skipped');
  await page.getByRole('button', { name: 'Close inspector' }).click();
  await page.locator('.component-card').filter({ has: page.getByRole('button', { name: 'Start flow from Start' }) }).getByRole('button', { name: 'Start flow from Start' }).click();
  await expect(page.locator('.run-log .badge')).toHaveText('completed');
  const closed = await (await request.get('/api/runs/current', { headers })).json();
  expect(closed.events.some((e: { nodeId: string; gateOpen?: boolean }) => e.nodeId === gateNode.id && e.gateOpen === false)).toBeTruthy();
  expect(closed.events.some((e: { nodeId: string; status: string }) => e.nodeId === 'after' && e.status === 'skipped')).toBeTruthy();
  await expect(page.locator('.gate-closed .live-status')).toHaveText('Closed');
  await page.getByRole('button', { name: 'Hide run output' }).click();
  await page.locator('.component-title').filter({ has: page.getByText('Gate', { exact: true }) }).click();
  await inspector.getByLabel('Open gate when').selectOption('any');
  await page.getByRole('button', { name: 'Close inspector' }).click();
  await page.getByRole('button', { name: 'Start flow from Start' }).click();
  await expect(page.locator('.run-log .badge')).toHaveText('completed');
  const opened = await (await request.get('/api/runs/current', { headers })).json();
  expect(opened.events.some((e: { nodeId: string; gateOpen?: boolean }) => e.nodeId === gateNode.id && e.gateOpen === true)).toBeTruthy();
  expect(opened.events.some((e: { nodeId: string; status: string }) => e.nodeId === 'after' && e.status === 'completed')).toBeTruthy();
  expect(errors).toEqual([]);
});
