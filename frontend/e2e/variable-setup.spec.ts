import { expect, test } from '@playwright/test';
import type { Workflow } from '../src/types';

test('adds missing values from Settings and from an unsaved connector field', async ({ page, request }) => {
  const headers = { 'X-SimBridge-Session': 'integration-test-session' };
  const getWorkflow = async (): Promise<Workflow> => (await request.get('/api/workflow', { headers })).json();
  const original = await getWorkflow();
  const settingsKey = 'SIMBRIDGE_TEST_SETTINGS_SETUP';
  const draftKey = 'SIMBRIDGE_TEST_DRAFT_SETUP';
  const workflow: Workflow = {
    ...original,
    components: [{
      id: 'secret-api', type: 'api', name: 'Secret setup API', enabled: true, lastUpdate: 'Never',
      settings: { authentication: 'bearer', secret_environment_variable: settingsKey },
    }],
    graph: { ...original.graph, connections: [], nodes: [{
      id: 'secret-api-node', connectorId: 'secret-api', x: 100, y: 120, actions: [],
    }] },
  };
  expect((await request.put('/api/workflow', { headers, data: workflow })).ok()).toBeTruthy();
  try {
    await page.goto('/#session=integration-test-session');
    const navigation = page.getByRole('navigation', { name: 'Main navigation' });
    await navigation.getByRole('button', { name: 'Settings', exact: true }).click();
    await page.getByRole('button', { name: 'System variables', exact: true }).click();
    const settingsAction = page.getByRole('button', { name: 'Add value for ' + settingsKey });
    await settingsAction.click();
    await expect(page.getByLabel('Variable name', { exact: true })).toHaveValue(settingsKey);
    await expect(page.getByLabel('Variable value', { exact: true })).toBeFocused();
    await page.getByLabel('Variable value', { exact: true }).fill('test-settings-value');
    await page.locator('form').getByRole('button', { name: 'Save', exact: true }).click();
    await expect(settingsAction).toBeHidden();

    await navigation.getByRole('button', { name: 'Workflow', exact: true }).click();
    await page.locator('.component-title').click();
    await page.getByRole('button', { name: 'Configure API', exact: true }).click();
    const connector = page.getByRole('dialog', { name: 'Secret setup API' });
    const field = connector.getByLabel('Secret environment variable name');
    await expect(connector.getByRole('button', { name: 'Add value for ' + settingsKey })).toHaveCount(0);
    await field.fill(draftKey);
    const draftAction = connector.getByRole('button', { name: 'Add value for ' + draftKey });
    await draftAction.click();
    const setup = page.getByRole('dialog', { name: 'Add system variable' });
    await expect(setup.getByLabel('Variable name')).toHaveValue(draftKey);
    await expect(setup.getByLabel('Variable value')).toBeFocused();
    await setup.getByLabel('Variable value').fill('test-draft-value');
    await setup.getByRole('button', { name: 'Save', exact: true }).click();
    await expect(setup).toBeHidden();
    await expect(draftAction).toHaveCount(0);
    await expect(field).toHaveValue(draftKey);
    expect((await getWorkflow()).components[0].settings.secret_environment_variable).toBe(settingsKey);
  } finally {
    for (const key of [settingsKey, draftKey]) await request.delete('/api/system-variables/' + key, { headers });
    const current = await getWorkflow();
    expect((await request.put('/api/workflow', { headers, data: { ...original, revision: current.revision } })).ok()).toBeTruthy();
  }
});
