import { test, expect } from '@playwright/test';

test('view snapping can be turned off while node selection remains available', async ({ page, request, browser, baseURL }) => {
  const headers = { 'X-SimBridge-Session': 'integration-test-session' };
  expect((await request.put('/api/view-preferences', { headers, data: { snapToNode: true, snapToGrid: false } })).ok()).toBeTruthy();
  const document = await (await request.get('/api/workflow', { headers })).json();
  document.components = [
    { id: 'snap-start', name: 'Start', type: 'start', enabled: true, settings: { recurring: false, interval_minutes: 10 } },
    { id: 'snap-a', name: 'First check', type: 'debug', enabled: true, settings: { message: 'first' } },
    { id: 'snap-b', name: 'Second check', type: 'debug', enabled: true, settings: { message: 'second' } },
  ];
  document.graph.nodes = document.components.map((component: { id: string; type: string }, index: number) => ({
    id: component.id, connectorId: component.id, x: index * 500, y: 100,
    actions: [{ action: component.type === 'start' ? 'start_flow' : 'debug_print', enabled: true }],
  }));
  document.graph.connections = [
    { sourceNodeId: 'snap-start', targetNodeId: 'snap-a', condition: 'always' },
    { sourceNodeId: 'snap-a', targetNodeId: 'snap-b', condition: 'always' },
  ];
  const saved = await (await request.put('/api/workflow', { headers, data: document })).json();
  expect(saved.diagnostics).toEqual([]);
  await page.goto('/#session=integration-test-session');
  const toggle = page.getByRole('button', { name: 'Keep selected node in view' });
  await expect(toggle).toHaveAttribute('aria-pressed', 'true');
  await toggle.click();
  await expect(toggle).toHaveText(/Off/);
  const gridToggle = page.getByRole('button', { name: 'Snap to grid', exact: true });
  await expect(gridToggle).toHaveAttribute('aria-pressed', 'false');
  const viewport = page.locator('.react-flow__viewport');
  const transform = () => viewport.evaluate(element => getComputedStyle(element).transform);
  await page.locator('.react-flow__node').filter({ hasText: 'First check' }).locator('.component-title').click();
  await expect(page.locator('.inspector h2')).toHaveText('First check');
  const before = await transform();
  await page.locator('.react-flow__node').filter({ hasText: 'Second check' }).locator('.component-title').click();
  await expect(page.locator('.inspector h2')).toHaveText('Second check');
  await page.waitForTimeout(250);
  expect(await transform()).toBe(before);
  await toggle.click();
  await expect(toggle).toHaveAttribute('aria-pressed', 'true');
  const scale = () => viewport.evaluate(element => new DOMMatrixReadOnly(getComputedStyle(element).transform).a);
  const originalScale = await scale();
  await page.getByRole('button', { name: 'Zoom in', exact: true }).click();
  await expect.poll(scale).toBeGreaterThan(originalScale);
  // Zoom controls animate, so use the settled scale as the reference for panel changes.
  await expect.poll(scale).toBeCloseTo(originalScale * 1.2, 1);
  const zoomedScale = await scale();
  await page.getByRole('button', { name: 'Run output', exact: true }).click();
  await expect(page.locator('.run-log')).toBeVisible();
  await expect.poll(scale).toBeCloseTo(zoomedScale, 1);
  await page.getByRole('button', { name: 'Hide run output', exact: true }).click();
  await expect.poll(scale).toBeCloseTo(zoomedScale, 1);
  await toggle.click();
  await page.reload();
  await expect(toggle).toHaveAttribute('aria-pressed', 'false');
  await expect(toggle).toHaveText(/Off/);
  await gridToggle.click();
  await expect(gridToggle).toHaveAttribute('aria-pressed', 'true');
  await expect(toggle).toHaveAttribute('aria-pressed', 'false');
  const dragged = page.locator('.react-flow__node').filter({ hasText: 'First check' });
  const position = () => dragged.evaluate(element => {
    const matrix = new DOMMatrixReadOnly(getComputedStyle(element).transform);
    return [matrix.m41, matrix.m42];
  });
  const previousPosition = await position();
  const box = (await dragged.locator('.component-title').boundingBox())!;
  await page.mouse.move(box.x + 10, box.y + 10);
  await page.mouse.down();
  await page.mouse.move(box.x + 47, box.y + 39, { steps: 10 });
  await page.mouse.up();
  const snappedPosition = await position();
  expect(snappedPosition).not.toEqual(previousPosition);
  expect(snappedPosition.every(coordinate => coordinate % 20 === 0)).toBeTruthy();
  const reopened = await browser.newPage();
  try {
    await reopened.goto(new URL('/#session=integration-test-session', baseURL).href);
    await expect(reopened.getByRole('button', { name: 'Keep selected node in view' })).toHaveAttribute('aria-pressed', 'false');
    await expect(reopened.getByRole('button', { name: 'Snap to grid', exact: true })).toHaveAttribute('aria-pressed', 'true');
  } finally {
    await reopened.close();
  }
});
