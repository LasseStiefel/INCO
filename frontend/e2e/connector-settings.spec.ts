import { expect, test } from '@playwright/test';
import { writeFile, rm } from 'node:fs/promises';
import { dirname, join } from 'node:path';
import type { Run, Workflow } from '../src/types';

test('configure a connector sample and validate its live output', async ({ page, request }) => {
  const headers = { 'X-SimBridge-Session': 'integration-test-session' };
  const readWorkflow = async (): Promise<Workflow> =>
    (await request.get('/api/workflow', { headers })).json();
  const original = await readWorkflow();
  const workbook = String(
    original.components.find((component) => component.id === 'excel-1')?.settings.file_path,
  );
  const file = 'connector-editor-live.json';
  const filePath = join(dirname(workbook), file);
  const fixture = (order: string) => ({ Response: { Row: [{ SKU: order, Quantity: '12' }] } });
  await writeFile(filePath, JSON.stringify(fixture('LIVE-12')));
  const component = {
    id: crypto.randomUUID(),
    name: 'Orders from file',
    type: 'read_data',
    settings: {},
    enabled: true,
    lastUpdate: 'Never',
  };
  try {
    const saved = await request.put('/api/workflow', {
      headers,
      data: {
        ...original,
        components: [component],
        graph: {
          ...original.graph,
          connections: [],
          nodes: [
            {
              id: 'preview-node',
              connectorId: component.id,
              x: 80,
              y: 120,
              actions: [{ action: 'read_data', enabled: true, outputPath: '' }],
            },
          ],
        },
      },
    });
    expect(saved.ok()).toBeTruthy();

    await page.goto('/#session=integration-test-session');
    await page.locator('.component-title').click();
    const open = page.getByRole('button', { name: 'Configure Read Data', exact: true });
    await open.click();
    const dialog = page.getByRole('dialog', { name: component.name });
    const previewData = dialog.getByRole('combobox', { name: 'Preview data', exact: true });
    await previewData.selectOption('latest');
    await expect(dialog.getByText('Run this connector to make its data available here.')).toBeVisible();
    await previewData.selectOption('saved');
    await dialog.getByLabel('Source path in the project folder', { exact: true }).fill(`${file}`);
    await dialog.getByRole('button', { name: 'Sample sources' }).click();
    const fileChoice = page.waitForEvent('filechooser');
    await page.getByRole('menuitem', { name: 'Select data from file' }).click();
    await (
      await fileChoice
    ).setFiles({
      name: 'old-orders.json',
      mimeType: 'application/json',
      buffer: Buffer.from(JSON.stringify({ records: [fixture('TEST-01')] })),
    });
    await expect(dialog.getByRole('status')).toContainText('Sample saved.');
    await dialog.getByRole('tab', { name: 'Standard' }).click();
    await expect(dialog.getByText('Save Connection before configuring this tab.')).toBeVisible();
    await dialog.getByRole('tab', { name: 'Connection' }).click();
    await dialog.getByRole('button', { name: 'Save Connection' }).click();
    await expect(dialog.getByRole('status')).toContainText('Connection saved.');
    await dialog.getByRole('button', { name: 'Close', exact: true }).click();
    await page.getByRole('button', { name: 'Test node', exact: true }).click();
    await expect(page.getByRole('button', { name: 'Continue run', exact: true })).toBeVisible();
    await open.click();
    await previewData.selectOption('latest');
    await expect(dialog.locator('.connector-sample > p')).toContainText('Latest run');
    await previewData.selectOption('saved');

    await dialog.getByRole('tab', { name: 'Standard' }).click();
    await dialog.getByLabel('Data path', { exact: true }).fill('/0/Response/Row');
    await dialog.getByRole('button', { name: 'Save Standard' }).click();
    await expect(dialog.getByRole('table', { name: 'Standard table preview' })).toContainText(
      'TEST-01',
    );
    await expect(dialog.getByText('Standard saved.', { exact: true })).toBeVisible();
    await dialog.getByRole('tab', { name: 'Data types' }).click();
    await dialog.getByLabel('Outgoing type for Quantity', { exact: true }).selectOption('integer');
    await dialog.getByRole('button', { name: 'Save Data types' }).click();
    await expect(dialog.getByText('Data types saved.', { exact: true })).toBeVisible();
    await dialog.getByRole('tab', { name: 'Semantics' }).click();
    await dialog.getByRole('button', { name: 'Add column rule' }).click();
    await dialog.getByLabel('Output column name').fill('Order');
    await dialog.getByRole('button', { name: 'Save Semantics' }).click();
    await expect(dialog.getByText('Semantics saved.', { exact: true })).toBeVisible();
    await dialog.getByRole('tab', { name: 'Validation' }).click();
    await dialog.getByLabel('Minimum rows (optional)').fill('1');
    await dialog.getByRole('button', { name: 'Save Validation' }).click();
    await expect(dialog.getByText('Validation saved.', { exact: true })).toBeVisible();
    await dialog.getByRole('button', { name: 'Close', exact: true }).click();
    await rm(filePath);
    await page.getByRole('button', { name: 'Continue run', exact: true }).click();
    await expect(page.locator('.run-log .badge')).toHaveText('completed');
    await writeFile(filePath, JSON.stringify(fixture('LIVE-12')));
    await open.click();
    const configured = (await readWorkflow()).components[0].pipeline!;
    expect(configured.savedThrough).toBe(4);
    await dialog.getByRole('tab', { name: 'Connection' }).click();
    await dialog.getByLabel('Source path in the project folder', { exact: true }).fill(`./${file}`);
    await dialog.getByRole('button', { name: 'Save Connection' }).click();
    await expect(dialog.getByText('Connection saved.', { exact: true })).toBeVisible();
    expect((await readWorkflow()).components[0].pipeline).toEqual(configured);

    await dialog.getByRole('tab', { name: 'Standard' }).click();
    await dialog.getByLabel('Data path', { exact: true }).fill('/0/Response/Row/0');
    await dialog.getByRole('button', { name: 'Save Standard' }).click();
    await expect(dialog.getByText('Standard saved.', { exact: true })).toBeVisible();
    expect((await readWorkflow()).components[0].pipeline).toEqual({
      ...configured, structure: { ...configured.structure, path: '/0/Response/Row/0' },
    });
    await dialog.getByRole('button', { name: 'Close', exact: true }).first().click();

    await page.reload();
    await page.locator('.component-title').click();
    await open.click();
    await dialog.getByRole('tab', { name: 'Semantics' }).click();
    await expect(dialog.getByRole('table', { name: 'Semantics table preview' })).toContainText(
      'TEST-01',
    );
    await dialog.getByRole('button', { name: 'Close', exact: true }).first().click();
    await page.getByRole('button', { name: 'Test node', exact: true }).click();
    await expect(page.locator('.run-log .badge')).toHaveText('completed');
    await open.click();
    await dialog.getByRole('tab', { name: 'Semantics' }).click();
    await expect(dialog.getByRole('table', { name: 'Semantics table preview' })).toContainText(
      'TEST-01',
    );
    await previewData.selectOption('latest');
    await expect(dialog.getByRole('table', { name: 'Semantics table preview' })).toContainText(
      'LIVE-12',
    );
    await dialog.getByRole('button', { name: 'Preview changes' }).click();
    await expect(dialog.getByRole('button', { name: 'Preview changes' })).toBeEnabled();
    await expect(dialog.getByRole('table', { name: 'Semantics table preview' })).toContainText(
      'LIVE-12',
    );
    await previewData.selectOption('saved');
    await expect(dialog.getByRole('table', { name: 'Semantics table preview' })).toContainText(
      'TEST-01',
    );
    await previewData.selectOption('latest');
    await dialog.getByRole('tab', { name: 'Validation' }).click();
    await dialog.getByLabel('Minimum rows (optional)').fill('');
    await dialog.getByRole('button', { name: 'Save Validation' }).click();
    await expect(dialog.getByText('Validation saved. Configuration sample replaced.')).toBeVisible();
    await expect(previewData).toHaveValue('saved');
    await dialog.getByRole('button', { name: 'Close', exact: true }).first().click();
    await open.click();
    await dialog.getByRole('tab', { name: 'Semantics' }).click();
    await expect(previewData).toHaveValue('saved');
    await expect(dialog.getByRole('table', { name: 'Semantics table preview' })).toContainText(
      'LIVE-12',
    );
  } finally {
    const run = await (await request.get('/api/runs/current', { headers })).json() as Run | null;
    if (run?.status === 'running') {
      await request.post(`/api/runs/${run.id}/cancel`, { headers });
      await expect.poll(async () => (await (await request.get('/api/runs/current', { headers })).json()).status)
        .not.toBe('running');
    }
    await request.put('/api/workflow', {
      headers,
      data: { ...original, revision: (await readWorkflow()).revision },
    });
    await rm(filePath, { force: true });
  }
});

test('Plant Simulation separates outgoing setup from incoming table settings', async ({ page }) => {
  await page.goto('/#session=integration-test-session');
  await page.getByRole('textbox', { name: 'Search components' }).fill('Plant Simulation');
  await page.getByRole('button', { name: /^Run Plant Simulation Run a Siemens/ }).click();
  await page.getByRole('button', { name: 'Configure Plant Simulation', exact: true }).click();
  const dialog = page.getByRole('dialog');
  const directions = dialog.getByRole('tablist', { name: 'Plant Simulation direction' });
  await expect(directions.getByRole('tab', { name: 'Outgoing', exact: true })).toHaveAttribute('aria-selected', 'true');
  await expect(dialog.getByRole('textbox', { name: /Model path/ })).toBeVisible();
  await expect(dialog.getByRole('textbox', { name: /Plant Simulation license/ })).toBeVisible();
  await expect(dialog.getByRole('textbox', { name: /Output DataTable path/ })).toHaveCount(0);
  await expect(dialog.getByText('Supply an input table', { exact: true })).toBeVisible();
  expect(await directions.evaluate(list => list.scrollWidth <= list.clientWidth)).toBe(true);
  await directions.getByRole('tab', { name: 'Incoming', exact: true }).click();
  await expect(dialog.getByRole('textbox', { name: /Output DataTable path/ })).toBeVisible();
  await expect(dialog.getByRole('textbox', { name: /Model path/ })).toHaveCount(0);
  await expect(dialog.getByText('Supply an input table', { exact: true })).toHaveCount(0);
  await expect(dialog.getByRole('tab', { name: 'Validation', exact: true })).toBeVisible();
});
