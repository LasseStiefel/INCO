import { describe, expect, it } from 'vitest';
import { incomingSources, upstreamSources } from './dataInputs';
import type { Workflow } from './types';

const workflow: Workflow = {
  version: 1,
  revision: 0,
  name: 'Inputs',
  components: [
    { id: 'start-c', name: 'Start', type: 'start', enabled: true, lastUpdate: '', settings: {} },
    { id: 'read-c', name: 'Read orders', type: 'read_data', enabled: true, lastUpdate: '', settings: {} },
    { id: 'gate-c', name: 'Check orders', type: 'gate', enabled: true, lastUpdate: '', settings: {} },
    { id: 'target-c', name: 'Save orders', type: 'save_json', enabled: true, lastUpdate: '', settings: {} },
    { id: 'other-c', name: 'Unrelated source', type: 'read_data', enabled: true, lastUpdate: '', settings: {} },
  ],
  graph: {
    version: 2,
    nodes: [
      { id: 'start', connectorId: 'start-c', x: 0, y: 0, actions: [] },
      { id: 'read', connectorId: 'read-c', x: 0, y: 0, actions: [] },
      { id: 'gate', connectorId: 'gate-c', x: 0, y: 0, actions: [] },
      { id: 'target', connectorId: 'target-c', x: 0, y: 0, actions: [] },
      { id: 'other', connectorId: 'other-c', x: 0, y: 0, actions: [] },
    ],
    connections: [
      { sourceNodeId: 'start', targetNodeId: 'read' },
      { sourceNodeId: 'read', targetNodeId: 'gate' },
      { sourceNodeId: 'gate', targetNodeId: 'target' },
      { sourceNodeId: 'start', targetNodeId: 'other' },
    ],
  },
};

describe('workflow data source choices', () => {
  it('limits Plant Simulation inputs to direct predecessors in a serial and parallel graph', () => {
    const document = structuredClone(workflow);
    document.components.find(component => component.id === 'other-c')!.name = 'Parallel source';
    document.components.push(
      { id: 'later-c', name: 'Latest orders', type: 'gate', enabled: true, lastUpdate: '', settings: {} },
      { id: 'plant-c', name: 'Plant Simulation', type: 'runpltsim', enabled: true, lastUpdate: '', settings: {} },
    );
    document.graph.nodes.push(
      { id: 'later', connectorId: 'later-c', x: 0, y: 0, actions: [] },
      { id: 'plant', connectorId: 'plant-c', x: 0, y: 0, actions: [] },
    );
    document.graph.connections.push(
      { sourceNodeId: 'target', targetNodeId: 'later' },
      { sourceNodeId: 'later', targetNodeId: 'plant' },
      { sourceNodeId: 'other', targetNodeId: 'plant' },
    );

    expect(incomingSources(document, 'plant-c')).toEqual([
      { id: 'other', name: 'Parallel source' },
      { id: 'later', name: 'Latest orders' },
    ]);
  });

  it('limits each node to reachable upstream data nodes and excludes Start and unrelated branches', () => {
    expect(upstreamSources(workflow, 'target-c')).toEqual([
      { id: 'read', name: 'Read orders' },
      { id: 'gate', name: 'Check orders' },
    ]);
  });

  it('offers no workflow data sources to a root node', () => {
    expect(upstreamSources(workflow, 'other-c')).toEqual([]);
  });

  it('treats Data Fiddler as a new data envelope for downstream choices', () => {
    const document = structuredClone(workflow);
    document.components.push({ id: 'fiddler-c', name: 'Prepare', type: 'json_fiddler', enabled: true, lastUpdate: '', settings: {} });
    document.components.push({ id: 'after-c', name: 'After prepare', type: 'save_json', enabled: true, lastUpdate: '', settings: {} });
    document.graph.nodes.push(
      { id: 'fiddler', connectorId: 'fiddler-c', x: 0, y: 0, actions: [] },
      { id: 'after', connectorId: 'after-c', x: 0, y: 0, actions: [] },
    );
    document.graph.connections.push(
      { sourceNodeId: 'read', targetNodeId: 'fiddler' },
      { sourceNodeId: 'fiddler', targetNodeId: 'after' },
    );

    expect(upstreamSources(document, 'after-c')).toEqual([{ id: 'fiddler', name: 'Prepare' }]);
  });
});
