import { renderToStaticMarkup } from 'react-dom/server';
import { expect, it, vi } from 'vitest';
import { PlantSimulationEditor } from './PlantSimulationEditor';
import { useWorkspace } from './store';
import type { Component, Definition, Workflow } from './types';

vi.mock('./api', () => ({ pickFile: vi.fn(), pickSaveFile: vi.fn() }));
vi.mock('./dataInputs', () => ({
  incomingSources: (_document: Workflow | null | undefined, componentId: string) =>
    componentId === 'plant' ? [
      { id: 'orders', name: 'Orders' },
      { id: 'inventory', name: 'Inventory' },
    ] : [],
  upstreamSources: () => [],
  hasUpstreamMerge: () => false,
}));

it('shows one simulation visibility toggle and keeps the output setting available', () => {
  const component: Component = {
    id: 'plant', name: 'Plant', type: 'runpltsim', enabled: true, lastUpdate: 'Never',
    settings: { pltsim_show_simulation: false, custom_sim_end_mode: false },
  };
  const definition: Definition = {
    type: 'runpltsim', displayName: 'Run Plant Simulation', editorKind: 'plant_simulation',
    helpText: '', defaultOutputPath: '', actions: [], defaults: {},
    fields: [
      { key: 'custom_sim_end_mode', label: 'Custom simulation end', kind: 'Boolean', required: false, placeholder: '' },
      { key: 'pltsim_data_table_return', label: 'Output DataTable path', kind: 'Text', required: true, placeholder: '' },
      { key: 'pltsim_show_simulation', label: 'Show simulation model during execution', kind: 'Boolean', required: false, placeholder: '' },
    ],
  };
  const document: Workflow = {
    version: 1, revision: 0, name: 'Test', components: [component],
    graph: { version: 2, nodes: [], connections: [] },
  };
  useWorkspace.getState().load(document);
  const render = () => renderToStaticMarkup(<PlantSimulationEditor component={component} definition={definition} disabled={false} />);

  const hidden = render();
  expect(hidden.match(/Show simulation model during execution/g)).toHaveLength(1);
  expect(hidden.match(/Custom simulation end/g)).toHaveLength(1);
  expect(hidden).toContain('Output DataTable path');
  expect(hidden).not.toMatch(/Show simulation model during execution<\/span><button[^>]*role="checkbox"[^>]*aria-checked="true"/);

  component.settings.pltsim_show_simulation = true;
  const visible = render();
  expect(visible.match(/Show simulation model during execution/g)).toHaveLength(1);
  expect(visible).toMatch(/Show simulation model during execution<\/span><button[^>]*role="checkbox"[^>]*aria-checked="true"/);
});

it('shows a DataTable field per incoming node without the per-node mode toggle', () => {
  const component: Component = {
    id: 'plant', name: 'Plant', type: 'runpltsim', enabled: true, lastUpdate: 'Never',
    settings: {
      send_input_data: true,
      pltsim_input_tables: { orders: '.Models.Model.Orders', inventory: '' },
    },
  };
  const definition: Definition = {
    type: 'runpltsim', displayName: 'Run Plant Simulation', editorKind: 'plant_simulation',
    helpText: '', defaultOutputPath: '', actions: [], defaults: {},
    fields: [
      { key: 'send_input_data', label: 'Send incoming data to Plant Simulation', kind: 'Boolean', required: false, placeholder: '' },
      { key: 'send_input_data_per_node', label: 'Write each incoming node to its own DataTable', kind: 'Boolean', required: false, placeholder: '' },
    ],
  };
  const document: Workflow = {
    version: 1, revision: 0, name: 'Test',
    components: [
      component,
      { id: 'orders-c', name: 'Orders', type: 'excel', enabled: true, lastUpdate: '', settings: {} },
      { id: 'inventory-c', name: 'Inventory', type: 'sql', enabled: true, lastUpdate: '', settings: {} },
    ],
    graph: {
      version: 2,
      nodes: [
        { id: 'plant', connectorId: 'plant', x: 0, y: 0, actions: [] },
        { id: 'orders', connectorId: 'orders-c', x: 0, y: 0, actions: [] },
        { id: 'inventory', connectorId: 'inventory-c', x: 0, y: 0, actions: [] },
      ],
      connections: [
        { sourceNodeId: 'orders', targetNodeId: 'plant' },
        { sourceNodeId: 'inventory', targetNodeId: 'plant' },
      ],
    },
  };
  useWorkspace.getState().load(document);
  const markup = renderToStaticMarkup(
    <PlantSimulationEditor component={component} definition={definition} disabled={false} />,
  );
  expect(markup).toContain('Orders DataTable');
  expect(markup).toContain('Inventory DataTable');
  expect(markup).not.toContain('Write each incoming node to its own DataTable');
  expect(markup).toContain('value=".Models.Model.Orders"');
  expect(markup).toContain('Leave a path empty to skip writing that source.');
});
