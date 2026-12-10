import { expect, test } from '@playwright/test';

test('Shift-click selects a group that can be copied, pasted, deleted and restored', async ({ page }) => {
  const ids = ['first', 'second', 'third'];
  const workflow = {
    name: 'Selection test', version: 1, revision: 1,
    components: ids.map(id => ({ id, name: id, type: 'debug', enabled: true, settings: {} })),
    graph: {
      version: 2,
      nodes: ids.map((id, index) => ({ id, connectorId: id, x: index * 300, y: 80, actions: [] })),
      connections: [
        { sourceNodeId: 'first', targetNodeId: 'second' },
        { sourceNodeId: 'second', targetNodeId: 'third' },
      ],
    },
  };
  await page.route('**/api/**', route => {
    switch (new URL(route.request().url()).pathname) {
      case '/api/workflow': return route.fulfill({ json: workflow });
      case '/api/project': return route.fulfill({ json: { path: 'example.inco', isJsonWorkflow: false } });
      case '/api/project/trust': return route.fulfill({ json: { state: 'trusted' } });
      case '/api/project/startup': return route.fulfill({ json: { choice: 'reopen' } });
      case '/api/start-schedule': return route.fulfill({ json: {} });
      case '/api/view-preferences': return route.fulfill({ json: { snapToNode: false } });
      case '/api/catalog': return route.fulfill({ json: [{
        type: 'debug', displayName: 'Debug', category: 'system', editorKind: 'schema',
        fields: [], actions: [], defaults: {}, helpText: '', defaultOutputPath: '',
      }] });
      default: return route.fulfill({ json: null });
    }
  });
  await page.goto('/#session=node-selection-test');
  const title = (id: string) => page.getByTestId(`rf__node-${id}`).locator('.component-title');
  const nodes = page.locator('.component-card');
  const selected = page.locator('.component-card.selected');
  const edges = page.locator('.react-flow__edge');
  await expect(nodes).toHaveCount(3);
  await title('first').click();
  await title('second').click({ modifiers: ['Shift'] });
  await expect(selected).toHaveCount(2);
  await title('first').click({ modifiers: ['Shift'] });
  await expect(selected).toHaveCount(1);
  await title('first').click({ modifiers: ['Shift'] });
  await expect(selected).toHaveCount(2);
  await page.keyboard.press('Control+c');
  await page.keyboard.press('Control+v');
  await expect(nodes).toHaveCount(5);
  await expect(selected).toHaveCount(2);
  await expect(edges).toHaveCount(3);
  const dialog = page.getByRole('dialog', { name: 'Delete 2 nodes?' });
  await page.getByRole('button', { name: 'Delete 2 nodes', exact: true }).click();
  await dialog.getByRole('button', { name: 'Cancel', exact: true }).click();
  await expect(selected).toHaveCount(2);
  await page.keyboard.press('Delete');
  await dialog.getByRole('button', { name: 'Delete nodes', exact: true }).click();
  await expect(nodes).toHaveCount(3);
  await expect(edges).toHaveCount(2);
  await page.getByRole('button', { name: 'Undo (Ctrl+Z)', exact: true }).click();
  await expect(nodes).toHaveCount(5);
  await expect(edges).toHaveCount(3);
});
