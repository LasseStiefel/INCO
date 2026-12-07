import { describe, expect, it } from 'vitest';
import { createRunView, formatElapsed } from './runView';
import type { GraphNode, Run, Workflow } from './types';

const nodes: GraphNode[] = ['source', 'yes', 'no'].map(id => ({
  id, connectorId: id, x: 0, y: 0,
  actions: [{ action: 'fetch_to_json', enabled: true, outputPath: '' }],
}));
const connections: Workflow['graph']['connections'] = [
  { sourceNodeId: 'source', targetNodeId: 'yes', condition: 'has_records' },
  { sourceNodeId: 'source', targetNodeId: 'no', condition: 'no_records' },
];
const start = '2026-01-01T00:00:00Z';
const event = (sequence: number, status: string, nodeId?: string, sourceNodeId?: string, targetNodeId?: string) => ({
  sequence, runId: 'run', nodeId, sourceNodeId, targetNodeId, action: nodeId ? 'fetch_to_json' : undefined,
  status, message: status, timestamp: `2026-01-01T00:00:${String(sequence).padStart(2, '0')}Z`,
});
const run: Run = {
  id: 'run', revision: 1, status: 'running', startedAt: start, plannedNodeIds: nodes.map(node => node.id),
  events: [
    event(1, 'running', 'source'), event(2, 'completed', 'source'),
    event(3, 'selected', undefined, 'source', 'yes'),
    event(4, 'skipped', undefined, 'source', 'no'),
    event(5, 'running', 'yes'), event(6, 'skipped', 'no'),
  ],
};

describe('workflow live view', () => {
  it('retains a closed gate verdict without treating its evaluation as a failure', () => {
    const completed = { ...run, status: 'completed', events: [
      { ...event(1, 'completed', 'source'), gateOpen: false, message: 'Gate closed.' },
      event(2, 'skipped', undefined, 'source', 'yes'), event(3, 'skipped', 'yes'),
    ] };
    const view = createRunView(nodes, connections, completed);
    expect(view.nodeStates.get('source')).toMatchObject({ status: 'completed', gateOpen: false });
    expect(view.nodeStates.get('yes')?.status).toBe('skipped');
    expect(view.edgeStates.get('source:yes')?.status).toBe('skipped');
  });
  it('shows parallel branch decisions and elapsed running time', () => {
    const view = createRunView(nodes, connections, run, Date.parse('2026-01-01T00:00:15Z'));
    expect(view.nodeStates.get('source')?.status).toBe('completed');
    expect(view.nodeStates.get('yes')).toMatchObject({ status: 'running', elapsedSeconds: 10 });
    expect(view.nodeStates.get('no')?.status).toBe('skipped');
    expect(view.edgeStates.get('source:yes')?.status).toBe('active');
    expect(view.edgeStates.get('source:no')?.status).toBe('skipped');
    expect(formatElapsed(75)).toBe('01:15');
  });

  it('marks selected branches complete or failed with their destination', () => {
    const finished = { ...run, status: 'failed', events: [...run.events, event(7, 'failed', 'yes')] };
    const view = createRunView(nodes, connections, finished);
    expect(view.nodeStates.get('yes')?.status).toBe('failed');
    expect(view.edgeStates.get('source:yes')?.status).toBe('failed');
  });
});
