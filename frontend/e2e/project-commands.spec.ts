import { expect, test } from '@playwright/test';

for (const destination of ['New', 'Open', 'Close']) {
  for (const choice of destination === 'Close' ? ['Discard and close', 'Cancel'] : ['Save and continue', 'Discard and continue', 'Cancel']) {
    test(`${destination} after ${choice.toLowerCase()}`, async ({ page }) => {
      const blank = (name: string) => ({ version: 1, revision: 1, name, components: [], graph: { nodes: [], connections: [] } });
      const requests: string[] = [];
      await page.addInitScript(() => {
        const listeners = new Set<(event: { data: unknown }) => void>();
        Object.defineProperty(window, 'chrome', { value: { webview: {
          addEventListener: (_: string, handler: (event: { data: unknown }) => void) => listeners.add(handler),
          removeEventListener: (_: string, handler: (event: { data: unknown }) => void) => listeners.delete(handler),
          postMessage: ({ type, id, discard }: { type: string; id: string; discard?: boolean }) => {
            if (type === 'closeConfirmation') {
              sessionStorage.setItem('test-close-response', JSON.stringify({ id, discard }));
              return;
            }
            const path = type === 'pickProjectOpen' ? 'destination.inco' : 'first-save.inco';
            queueMicrotask(() => listeners.forEach(handler => handler({ data: { id, path } })));
          },
        } } });
      });
      await page.route('**/api/**', async route => {
        const path = new URL(route.request().url()).pathname.slice(4);
        const method = route.request().method();
        if (method !== 'GET' && !path.startsWith('/project/draft/')) requests.push(method + ' ' + path);
        switch (method + ' ' + path) {
          case 'GET /catalog':
            return route.fulfill({ json: [{
              type: 'start', displayName: 'Start', category: 'system', defaults: { recurring: false, interval_minutes: 10 },
              editorKind: 'generic', defaultOutputPath: '', helpText: '',
              fields: [], actions: [{ key: 'start_flow', label: 'Start flow', defaultEnabled: true }],
            }] });
          case 'GET /start-schedule': return route.fulfill({ json: {} });
          case 'GET /workflow': return route.fulfill({ json: blank('Initial project') });
          case 'GET /project': return route.fulfill({ json: { path: null, isJsonWorkflow: false } });
          case 'PUT /project': return route.fulfill({ json: {
            document: route.request().postDataJSON().document, projectPath: 'first-save.inco', diagnostics: [],
          } });
          case 'POST /project/new': return route.fulfill({ json: blank('Blank project') });
          case 'POST /project/open':
            return route.fulfill({ json: { document: blank('Opened project'), isJsonWorkflow: false, missingSystemVariables: [] } });
          case 'GET /view-preferences': return route.fulfill({ json: { connectorSettingsModal: true } });
          default: return route.fulfill({ json: null });
        }
      });
      await page.goto('/');
      await page.getByRole('button', { name: 'Blank workflow' }).click();
      await page.getByRole('button', { name: 'Add Start node' }).click();
      await expect(page.getByText('Unsaved', { exact: true })).toBeVisible();
      if (destination === 'Close') {
        expect(await page.evaluate(() => window.simbridgeConfirmClose?.('test-close'))).toBe(true);
        const dialog = page.getByRole('dialog', { name: 'Unsaved changes' });
        await expect(dialog.getByRole('button', { name: 'Cancel', exact: true })).toBeFocused();
        await dialog.getByRole('button', { name: choice, exact: true }).click();
        await expect(dialog).toBeHidden();
        await expect.poll(() => page.evaluate(() => sessionStorage.getItem('test-close-response')))
          .toBe(JSON.stringify({ id: 'test-close', discard: choice === 'Discard and close' }));
        expect(requests).toEqual([]);
        return;
      }
      await page.getByRole('button', { name: 'File', exact: true }).click();
      await page.getByRole('menuitem', { name: destination, exact: true }).click();
      const confirmation = page.getByRole('dialog', { name: 'Unsaved project changes' });
      await confirmation.getByRole('button', { name: choice, exact: true }).click();
      await expect(confirmation).toBeHidden();
      if (choice === 'Cancel') {
        await expect(page.getByText('Unsaved', { exact: true })).toBeVisible();
        expect(requests).toEqual([]);
      } else {
        const title = destination === 'New' ? 'Blank project' : 'destination.inco';
        await expect(page.locator('.topbar-title')).toHaveText(title);
        expect(requests).toEqual([
          ...(choice === 'Save and continue' ? ['PUT /project'] : []),
          'POST /project/' + destination.toLowerCase(),
        ]);
      }
    });
  }
}
