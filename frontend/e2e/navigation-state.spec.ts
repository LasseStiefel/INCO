import { expect, test } from '@playwright/test';
import { writeFile, rm } from 'node:fs/promises';
import { join } from 'node:path';

test('navigation preserves a page-two row draft and protects the hidden canvas', async ({ page, request }) => {
  const headers = { 'X-SimBridge-Session': 'integration-test-session' };
  const workspace = await (await request.get('/api/workspace', { headers })).json();
  const file = 'navigation-state-example.json';
  const path = join(workspace.path, file);
  await writeFile(path, JSON.stringify({ table: Array.from({ length: 101 }, (_, index) => ({ Order: index + 1 })) }), { flag: 'wx' });
  try {
    await page.goto('/#session=integration-test-session');
    const navigation = page.getByRole('navigation', { name: 'Main navigation' });
    const data = navigation.getByRole('button', { name: 'Data', exact: true });
    const workflow = navigation.getByRole('button', { name: 'Workflow', exact: true });
    const edge = page.locator('.react-flow__edge-path').first();
    const midpoint = await edge.evaluate(element => {
      const path = element as SVGPathElement;
      const point = path.getPointAtLength(path.getTotalLength() / 2).matrixTransform(path.getScreenCTM()!);
      return { x: point.x, y: point.y };
    });
    await page.mouse.click(midpoint.x, midpoint.y);
    await expect(page.getByRole('group', { name: 'Selected connection' })).toBeVisible();

    await data.click();
    await page.keyboard.press('Delete');
    await page.getByRole('textbox', { name: 'Search files' }).fill('navigation-state');
    await page.getByRole('button', { name: new RegExp(file) }).click();
    await page.getByRole('button', { name: 'Next', exact: true }).click();
    await page.getByRole('button', { name: 'Edit row', exact: true }).click();
    await page.getByRole('textbox', { name: 'Edit row 101' }).fill('{"Order": 999}');
    await workflow.click();
    await expect(page.getByRole('group', { name: 'Selected connection' })).toBeVisible();
    await expect(page.getByText('Unsaved', { exact: true })).toBeHidden();
    await data.click();
    await expect(page.getByRole('textbox', { name: 'Search files' })).toHaveValue('navigation-state');
    await expect(page.getByRole('textbox', { name: 'Edit row 101' })).toHaveValue('{"Order": 999}');

    const settings = navigation.getByRole('button', { name: 'Settings', exact: true });
    await settings.click();
    await page.getByRole('button', { name: 'System variables' }).click();
    await workflow.click();
    await settings.click();
    await expect(page.getByRole('heading', { name: 'System Variables' })).toBeVisible();
  } finally { await rm(path, { force: true }); }
});
