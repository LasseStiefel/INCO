import { expect, test } from '@playwright/test';
import type { Workflow } from '../src/types';

const headers = { 'X-SimBridge-Session': 'integration-test-session' };

test('offers a previous draft without modifying the saved project until Save', async ({ request, page }) => {
  const getWorkflow = async (): Promise<Workflow> => (await request.get('/api/workflow', { headers })).json();
  const original = await getWorkflow();
  const project = await (await request.get('/api/project', { headers })).json();
  const id = crypto.randomUUID();
  const candidate = { ...original, name: 'Recovered local draft' };
  const draft = await request.put('/api/project/draft/' + id, { headers, data: { path: project.path, document: candidate } });
  expect(draft.ok()).toBeTruthy();
  try {
    await page.goto('/#session=integration-test-session');
    const prompt = page.getByRole('dialog', { name: 'Recover unsaved changes' });
    await expect(prompt).toContainText('fixture.inco');
    await prompt.getByRole('button', { name: 'Cancel' }).click();
    await page.getByRole('button', { name: 'File', exact: true }).click();
    await page.getByRole('menuitem', { name: 'Recover unsaved changes' }).click();
    await prompt.getByRole('button', { name: 'Recover draft' }).click();
    await expect(page.getByText('Unsaved', { exact: true })).toBeVisible();
    expect((await getWorkflow()).name).toBe(original.name);
    await page.getByRole('button', { name: 'Save', exact: true }).click();
    await expect.poll(async () => (await getWorkflow()).name).toBe(candidate.name);
    await expect.poll(async () => (await (await request.get('/api/project/draft', { headers })).json())).toBeNull();
  } finally {
    await request.delete('/api/project/draft/' + id, { headers });
    const latest = await getWorkflow();
    await request.put('/api/workflow', { headers, data: { ...original, revision: latest.revision } });
  }
});

test('applies system appearance live and restores the default layout from View', async ({ request, page }) => {
  const original = await (await request.get('/api/layout', { headers })).json();
  await request.put('/api/layout', { headers, data: { paletteWidth: 330, inspectorWidth: 410, showLogs: true } });
  let appearance = { theme: 'system', scale: 100 };
  await page.route('**/api/user-theme', async route => {
    if (route.request().method() === 'PUT') appearance = { ...appearance, ...route.request().postDataJSON() };
    await route.fulfill({ json: appearance });
  });
  try {
    await page.emulateMedia({ colorScheme: 'dark' });
    await page.goto('/#session=integration-test-session');
    await expect(page.locator('.app')).toHaveClass(/dark/);
    await expect(page.locator('.run-log')).toBeVisible();
    await page.getByRole('button', { name: 'Settings', exact: true }).click();
    await page.getByRole('button', { name: 'Editor & windows', exact: true }).click();
    await page.getByRole('button', { name: 'Reset layout', exact: true }).click();
    await expect(page.locator('.run-log')).toBeHidden();
    await expect.poll(async () => (await (await request.get('/api/layout', { headers })).json()).paletteWidth).toBe(238);

    await page.getByRole('button', { name: 'Appearance', exact: true }).click();
    await page.getByLabel('UI scale').selectOption('120');
    await expect.poll(() => page.locator('.topbar').evaluate(el => getComputedStyle(el).zoom)).toBe('1.2');
    await page.emulateMedia({ colorScheme: 'light' });
    await expect(page.locator('.app')).toHaveClass(/light/);
    await page.getByRole('combobox', { name: 'Theme', exact: true }).selectOption('dark');
    await expect(page.locator('.app')).toHaveClass(/dark/);
    await page.getByRole('button', { name: 'Editor', exact: true }).click();
    await expect(page.getByRole('checkbox', { name: 'Snap nodes to grid' })).toBeVisible();
    await page.getByRole('button', { name: 'About & diagnostics', exact: true }).click();
    await expect(page.getByRole('button', { name: 'Copy diagnostics' })).toBeEnabled();
  } finally {
    await request.put('/api/layout', { headers, data: original });
  }
});

test('offers a startup choice and keeps the previous project in Open Recent', async ({ request, page }) => {
  const project = await (await request.get('/api/project', { headers })).json();
  const startup = await (await request.get('/api/project/startup', { headers })).json();
  expect((await request.put('/api/project/startup', { headers, data: { choice: 'ask' } })).ok()).toBeTruthy();
  try {
    await page.goto('/#session=integration-test-session');
    const prompt = page.getByRole('dialog', { name: 'Open your workspace' });
    await expect(prompt.getByRole('button', { name: 'Reopen last project' })).toBeVisible();
    await prompt.getByRole('button', { name: 'Start with a blank workflow' }).click();
    await expect(page.getByRole('button', { name: 'Blank workflow' })).toBeVisible();
    await page.getByRole('button', { name: 'File', exact: true }).click();
    await page.getByRole('menuitem', { name: 'Open Recent', exact: true }).press('ArrowRight');
    const item = page.getByRole('menuitem', { name: /fixture\.inco/ });
    await expect(item).toContainText('simbridge-integration-tests-');
    await item.click();
    await expect(page.locator('.topbar-title')).toHaveText('fixture.inco');
  } finally {
    await request.put('/api/project/startup', { headers, data: startup });
    await request.post('/api/project/open', { headers, data: { path: project.path } });
  }
});
