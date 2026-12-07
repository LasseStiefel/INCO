import { expect, test } from '@playwright/test';

const headers = { 'X-Inco-Session': 'integration-test-session' };

test('review blocks a run until the workflow is trusted in Settings', async ({ page, request }) => {
  const { path } = await (await request.get('/api/project', { headers })).json();
  expect(path).toBeTruthy();
  const openProject = () => request.post('/api/project/open', { headers, data: { path } });
  expect((await openProject()).ok()).toBeTruthy();
  try {
    await page.goto('/#session=integration-test-session');
    const trust = page.getByRole('dialog', { name: 'Trust this workflow?' });
    await trust.getByRole('button', { name: 'Review workflow' }).click();
    await expect.poll(async () => (await (await request.get('/api/project/trust', { headers })).json()).state)
      .toBe('review');
    const workflow = await (await request.get('/api/workflow', { headers })).json();
    const run = await request.post('/api/runs', { headers, data: { revision: workflow.revision } });
    expect(run.status()).toBe(403);
    await page.getByRole('button', { name: /^Start flow from / }).click();
    const blocked = page.getByRole('dialog', { name: 'Workflow execution is blocked' });
    await expect(blocked).toBeVisible();
    await blocked.getByRole('button', { name: 'Open Settings' }).click();
    await page.getByRole('button', { name: 'Trust workflow', exact: true }).click();
    await expect.poll(async () => (await (await request.get('/api/project/trust', { headers })).json()).state)
      .toBe('trusted');
    await expect(page.getByText('Workflow in review mode')).toBeHidden();
  } finally {
    await request.put('/api/project/trust', { headers, data: { trusted: true } });
  }
});
