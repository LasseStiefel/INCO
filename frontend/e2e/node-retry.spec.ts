import { expect, test } from '@playwright/test';
import { copyFile, rename, rm, writeFile } from 'node:fs/promises';
import { dirname, join } from 'node:path';
import type { Run, Workflow } from '../src/types';

test('retries a failed node with retained input and continues downstream', async ({ page, request }, testInfo) => {
  const headers = { 'X-SimBridge-Session': 'integration-test-session' };
  const getWorkflow = async (): Promise<Workflow> => (await request.get('/api/workflow', { headers })).json();
  const getRun = async (): Promise<Run | null> => (await request.get('/api/runs/current', { headers })).json();
  const original = await getWorkflow();
  const excel = original.components.find(component => component.id === 'excel-1')!;
  const workbook = String(excel.settings.file_path);
  const source = join(dirname(workbook), 'node-retry-source.xlsx');
  const unavailableSource = source + '.bak';
  const output = join(dirname(workbook), 'node-retry-output.json');
  const correctedOutput = join(dirname(output), 'node-retry-corrected.json');
  const parallelOutput = join(dirname(output), 'node-retry-parallel.json');
  const document: Workflow = {
    ...original,
    components: [
      { id: 'retry-start', name: 'Start', enabled: true, type: 'start', settings: {}, lastUpdate: 'Never' },
      { ...excel, settings: { ...excel.settings, file_path: unavailableSource } },
      { id: 'retry-save', name: 'Save orders', enabled: true, type: 'save_json', settings: {}, lastUpdate: 'Never' },
      { id: 'retry-parallel', name: 'Save parallel orders', enabled: true, type: 'save_json', settings: {}, lastUpdate: 'Never' },
      { id: 'retry-debug', name: 'Check saved orders', enabled: true, type: 'debug', settings: {}, lastUpdate: 'Never' },
    ],
    graph: {
      version: original.graph.version,
      nodes: [
        { id: 'retry-start', connectorId: 'retry-start', x: 40, y: 180, actions: [{ action: 'start_flow', enabled: true, outputPath: '' }] },
        { id: 'retry-source', connectorId: excel.id, x: 320, y: 180, actions: [{ action: 'fetch_to_json', enabled: true, outputPath: '' }] },
        { id: 'retry-save', connectorId: 'retry-save', x: 600, y: 180, actions: [{ action: 'save_json', enabled: true, outputPath: 'node-retry-output.json', outputMode: 'create' }] },
        { id: 'retry-parallel', connectorId: 'retry-parallel', x: 600, y: 460, actions: [{ action: 'save_json', enabled: true, outputPath: 'node-retry-parallel.json', outputMode: 'create' }] },
        { id: 'retry-debug', connectorId: 'retry-debug', x: 880, y: 180, actions: [{ action: 'debug_print', enabled: true, outputPath: '' }] },
      ],
      connections: [
        { sourceNodeId: 'retry-start', targetNodeId: 'retry-source' },
        { sourceNodeId: 'retry-source', targetNodeId: 'retry-save' },
        { sourceNodeId: 'retry-save', targetNodeId: 'retry-debug' },
        { sourceNodeId: 'retry-source', targetNodeId: 'retry-parallel' },
      ],
    },
  };
  await copyFile(workbook, source);
  await writeFile(output, '{"table":[]}');
  try {
    expect((await request.put('/api/workflow', { headers, data: document })).ok()).toBeTruthy();
    await page.goto('/#session=integration-test-session');
    await page.getByRole('button', { name: 'Start flow from Start', exact: true }).click();
    const failedSource = page.locator('[data-id="retry-source"].react-flow__node');
    await expect(failedSource.getByRole('button', { name: 'Retry node and continue run' })).toBeVisible();
    await failedSource.locator('.component-title').click();
    await page.getByRole('button', { name: 'Configure Excel workbook', exact: true }).click();
    const settings = page.getByRole('dialog', { name: excel.name });
    await settings.getByRole('textbox', { name: 'Excel file *', exact: true }).fill(source);
    await settings.getByRole('button', { name: 'Save Connection' }).click();
    await expect(settings.getByRole('status')).toContainText('Connection saved.');
    await settings.getByRole('button', { name: 'Close', exact: true }).click();
    await page.getByRole('button', { name: 'Save and retry', exact: true }).click();
    await page.getByRole('button', { name: 'Close inspector' }).click();
    const failedNode = page.locator('[data-id="retry-save"].react-flow__node');
    const retry = failedNode.getByRole('button', { name: 'Retry node and continue run' });
    await expect(retry).toBeVisible();
    await expect(page.getByRole('button', { name: 'Retry node and continue run' })).toHaveCount(1);

    const initial = (await getRun())!;
    await retry.click();
    await expect.poll(async () => (await getRun())?.nodeRetries?.some(item => item.id !== initial.nodeRetries![0].id))
      .toBe(true);
    await expect(retry).toBeEnabled();

    const spacing = await failedNode.evaluate(node => {
      const elements = [node, ...node.querySelectorAll('.component-card, .node-retry')].map((element, index) => {
        const rect = element.getBoundingClientRect();
        return {
          id: ['failed-node', 'node-card', 'retry-button'][index],
          parentId: index === 0 ? undefined : 'failed-node',
          rect: { x: rect.x, y: rect.y, width: rect.width, height: rect.height },
          interactive: element.matches('button'),
          role: element.matches('button') ? 'button' : undefined,
          label: element.matches('button') ? element.textContent?.trim() : undefined,
          clientWidth: element.clientWidth,
          clientHeight: element.clientHeight,
          scrollWidth: element.scrollWidth,
          scrollHeight: element.scrollHeight,
        };
      });
      return { name: 'Failed node', viewport: { width: innerWidth, height: innerHeight }, elements };
    });
    expect(spacing.elements[2].rect.y).toBeGreaterThanOrEqual(spacing.elements[1].rect.y + spacing.elements[1].rect.height);
    await writeFile(testInfo.outputPath('retry-spacing.json'), JSON.stringify(spacing));

    await rename(source, unavailableSource);
    await failedNode.locator('.component-title').click();
    const inspector = page.getByRole('complementary', { name: 'Save Data settings' });
    const destination = inspector.getByLabel('New file path in the project folder');
    await destination.fill('node-retry-parallel.json');
    await inspector.getByRole('button', { name: 'Save and retry node' }).click();
    await expect(page.getByText('Parallel workflow branches cannot write to the same output file:', { exact: false })).toBeVisible();
    await destination.fill('node-retry-corrected.json');
    await inspector.getByRole('button', { name: 'Save and retry node' }).click();
    await expect(retry).toHaveCount(0);
    await expect.poll(async () => (await getRun())?.status).toBe('completed');
    const completed = (await getRun())!;
    expect(completed.id).toBe(initial.id);
    expect(completed.events.filter(event => event.nodeId === 'retry-source' && event.status === 'running')).toHaveLength(2);
    expect(completed.events.some(event => event.nodeId === 'retry-debug' && event.status === 'completed')).toBeTruthy();
    expect(await (await request.get('/api/data/content?name=node-retry-corrected.json', { headers })).text()).toContain('A123');
    expect((await getWorkflow()).graph.nodes.find(node => node.id === 'retry-save')?.actions[0].outputPath)
      .toBe('node-retry-corrected.json');
  } finally {
    const run = await getRun();
    if (run?.status === 'running') {
      await request.post(`/api/runs/${run.id}/cancel`, { headers });
      await expect.poll(async () => (await getRun())?.status).toBe('cancelled');
    }
    expect((await request.put('/api/workflow', { headers, data: { ...original, revision: (await getWorkflow()).revision } })).ok()).toBeTruthy();
    await Promise.all([source, unavailableSource, output, correctedOutput, parallelOutput].map(path => rm(path, { force: true })));
  }
});
