import { expect, test } from '@playwright/test';
import type { Definition, Workflow } from '../src/types';

test.use({ viewport: { width: 1000, height: 650 } });

test('connector settings and run errors are reachable at the minimum desktop size', async ({ page, request }, testInfo) => {
  const headers = { 'X-SimBridge-Session': 'integration-test-session' };
  const preferences = await (await request.get('/api/view-preferences', { headers })).json();
  expect((await request.put('/api/view-preferences', { headers, data: { snapToNode: true } })).ok()).toBeTruthy();
  const getWorkflow = async (): Promise<Workflow> => (await request.get('/api/workflow', { headers })).json();
  const workspace = await (await request.get('/api/workspace', { headers })).json();
  await page.addInitScript(workbook => {
    const listeners = new Set<(event: { data: unknown }) => void>();
    Object.defineProperty(window, 'chrome', { value: { webview: {
      addEventListener: (_: string, handler: (event: { data: unknown }) => void) => listeners.add(handler),
      removeEventListener: (_: string, handler: (event: { data: unknown }) => void) => listeners.delete(handler),
      postMessage: ({ type, id }: { type: string; id: string }) => {
        if (type === 'pickFile') queueMicrotask(() => listeners.forEach(handler => handler({ data: { id, path: workbook } })));
      },
    } } });
  }, workspace.path + '/orders.xlsx');
  const original = await getWorkflow();
  const catalog: Definition[] = await (await request.get('/api/catalog', { headers })).json();
  const excel = catalog.find(component => component.type === 'excel')!;
  const missingWorkbook = 'minimum-window-missing.xlsx';
  const workflow: Workflow = {
    ...original,
    components: [{
      id: 'minimum-window-excel', type: excel.type, name: 'Minimum-window workbook',
      enabled: true, lastUpdate: 'Never', settings: { ...excel.defaults, file_path: missingWorkbook },
    }],
    graph: {
      version: 2,
      nodes: [{ id: 'minimum-window-node', connectorId: 'minimum-window-excel', x: 120, y: 120,
        actions: [{ action: 'fetch_to_json', enabled: true, outputPath: '' }] }],
      connections: [],
    },
  };
  expect((await request.put('/api/workflow', { headers, data: workflow })).ok()).toBeTruthy();
  try {
    await page.goto('/#session=integration-test-session');
    await page.getByRole('button', { name: 'File', exact: true }).click();
    await expect(page.getByRole('menuitem', { name: 'Save As' })).toBeVisible();
    await page.keyboard.press('Escape');
    await page.locator('.component-title').click();
    await page.getByRole('button', { name: 'Configure Excel workbook', exact: true }).click();
    const settings = page.getByRole('dialog', { name: 'Minimum-window workbook' });
    const save = settings.getByRole('button', { name: 'Save Connection', exact: true });
    await expect(save).toBeInViewport({ ratio: 1 });
    await page.screenshot({ animations: 'disabled', path: testInfo.outputPath('connector-settings.png') });
    await save.click();
    await expect(settings.getByRole('status')).toContainText('Connection saved.');
    await page.keyboard.press('Escape');
    await expect(settings).toBeHidden();
    await expect(page.getByRole('button', { name: 'Configure Excel workbook', exact: true })).toBeFocused();

    await page.getByRole('button', { name: 'Test node', exact: true }).click();
    const error = page.locator('.run-log').getByText(/Excel file not found.*minimum-window-missing\.xlsx/i);
    await expect(error).toBeVisible();
    await expect(page.getByRole('complementary', { name: 'Component library' })).toBeHidden();
    await page.getByRole('button', { name: 'Close inspector' }).click();
    await error.click();
    await expect(page.getByRole('complementary', { name: 'Excel workbook settings' }).getByRole('alert')).toContainText('Waiting for retry');
    await error.scrollIntoViewIfNeeded();
    await expect(error).toBeInViewport();
    await expect(page.getByRole('button', { name: 'Retry node and continue run' })).toBeInViewport({ ratio: 0.99 });
    await page.screenshot({ animations: 'disabled', path: testInfo.outputPath('run-error.png') });
    await page.getByRole('button', { name: 'Choose workbook…' }).click();
    await expect(page.getByRole('button', { name: 'Save and retry', exact: true })).toBeVisible();
    await page.getByRole('button', { name: 'Stop run' }).click();
    await expect(page.getByRole('complementary', { name: 'Component library' })).toBeVisible();
  } finally {
    const run = await (await request.get('/api/runs/current', { headers })).json();
    if (run?.status === 'running') {
      await request.post(`/api/runs/${run.id}/cancel`, { headers });
      await expect.poll(async () => (await (await request.get('/api/runs/current', { headers })).json()).status).not.toBe('running');
    }
    expect((await request.put('/api/view-preferences', { headers, data: { snapToNode: preferences.snapToNode ?? true } })).ok()).toBeTruthy();
    const current = await getWorkflow();
    expect((await request.put('/api/workflow', { headers, data: { ...original, revision: current.revision } })).ok()).toBeTruthy();
  }
});
