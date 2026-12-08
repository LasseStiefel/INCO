import { test, expect } from '@playwright/test';

test('configure Data Fiddler rules before connecting streams and map append columns', async ({ page, request }) => {
  const headers = { 'X-SimBridge-Session': 'integration-test-session' };
  const source = { id: 'orders-a', name: 'Orders A', type: 'read_data', enabled: true, settings: { input_path: 'first.json' } };
  const second = { ...source, id: 'orders-b', name: 'Orders B' };
  const fiddler = { id: 'fiddler', name: 'Data Fiddler', type: 'json_fiddler', enabled: true, settings: {} };
  const template = await (await request.get('/api/workflow', { headers })).json();
  const nodes = [source, second, fiddler].map((component, index) => ({
    id: component.id, connectorId: component.id, x: index * 380, y: 0,
    actions: [{ action: component.type === 'read_data' ? 'read_data' : 'fetch_to_json', enabled: true }],
  }));
  const configure = async (sourceIds: string[], preserve = false) => {
    const latest = await (await request.get('/api/workflow', { headers })).json();
    const response = await request.put('/api/workflow', { headers, data: {
      ...template, revision: latest.revision, components: preserve ? latest.components : [source, second, fiddler],
      graph: { ...template.graph, nodes, connections: sourceIds.map(id => ({ sourceNodeId: id, targetNodeId: 'fiddler' })) },
    } });
    expect(response.ok()).toBeTruthy();
    await page.goto(`/?inputs=${sourceIds.length}#session=integration-test-session`);
    await page.locator('.react-flow__node[data-id="fiddler"] .component-title').click();
  };
  try {
    const combine = page.getByLabel('Combine incoming streams');
    await configure([]);
    await expect(combine).toHaveCount(0);
    await page.getByRole('button', { name: 'Add operation', exact: true }).click();
    await page.getByRole('button', { name: /^Remove columns Remove/ }).click();
    await page.getByLabel('Columns to remove').fill('InternalCode, Notes');
    await page.getByRole('button', { name: 'Save', exact: true }).click();
    await expect(page.getByText('Saved', { exact: true })).toBeVisible();

    await configure(['orders-a'], true);
    await expect(combine).toHaveCount(0);
    await expect(page.getByLabel('Columns to remove')).toHaveValue('InternalCode, Notes');

    await configure(['orders-a', 'orders-b'], true);
    await expect(combine).toBeVisible();
    await page.getByRole('button', { name: 'Add column mapping for Orders B' }).click();
    await page.getByLabel('Input column', { exact: true }).fill('item_id');
    await page.getByLabel('Output column', { exact: true }).fill('SKU');
    await page.getByRole('button', { name: 'Save', exact: true }).click();
    await expect(page.getByText('Saved', { exact: true })).toBeVisible();
    const saved = await (await request.get('/api/workflow', { headers })).json();
    expect(saved.components.find((item: { id: string }) => item.id === 'fiddler').settings.append_columns).toEqual([
      expect.objectContaining({ source_id: 'orders-b', input_column: 'item_id', output_column: 'SKU' }),
    ]);
  } finally {
    const latest = await (await request.get('/api/workflow', { headers })).json();
    const restored = await request.put('/api/workflow', { headers, data: { ...template, revision: latest.revision } });
    expect(restored.ok()).toBeTruthy();
  }
});
