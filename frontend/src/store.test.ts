import { beforeEach, describe, expect, it } from 'vitest';
import { connectionError, useWorkspace } from './store';
import type { Definition, Workflow } from './types';
const empty: Workflow = {
  version: 1,
  revision: 0,
  name: 'Test',
  components: [],
  graph: { version: 2, nodes: [], connections: [] },
};
const excel: Definition = {
  type: 'excel',
  displayName: 'Excel',
  editorKind: 'schema',
  helpText: '',
  defaultOutputPath: 'orders.json',
  fields: [],
  actions: [{ key: 'fetch_to_json', label: 'Fetch', defaultEnabled: true }],
  defaults: { sheet_name: 'Orders' },
};
beforeEach(() => useWorkspace.getState().load(structuredClone(empty)));
it('Start nodes reject incoming connections while allowing outgoing connections', () => {
  useWorkspace.getState().add({ ...excel, type: 'start', displayName: 'Start' });
  useWorkspace.getState().add(excel);
  const document = useWorkspace.getState().document!;
  const [start, target] = document.graph.nodes;
  expect(connectionError(document, target.id, start.id)).toBe('Start nodes cannot have incoming connections.');
  expect(connectionError(document, start.id, target.id)).toBeNull();
});
describe('workflow command history', () => {
  it('pastes independent nodes with only their internal connections and remaps Fiddler sources', () => {
    const state = useWorkspace.getState();
    state.add(excel);
    state.add(excel);
    state.add({ ...excel, type: 'json_fiddler' });
    const [external, source, fiddler] = useWorkspace.getState().document!.graph.nodes;
    state.edit(draft => {
      draft.components[2].settings.input_paths = [`node:${source.id}`];
      draft.components[2].settings.append_columns = [{ source_id: source.id }];
      draft.graph.connections.push(
        { sourceNodeId: external.id, targetNodeId: fiddler.id },
        { sourceNodeId: source.id, targetNodeId: fiddler.id, condition: 'has_records' },
      );
    });
    state.selectMany([source.id, fiddler.id]);
    state.copyNodes();
    state.pasteNodes();
    const { document, selectedIds } = useWorkspace.getState();
    const [, , , pastedSource, pastedFiddler] = document!.graph.nodes;
    expect(selectedIds).toEqual([pastedSource.id, pastedFiddler.id]);
    expect(pastedSource.connectorId).not.toBe(source.connectorId);
    expect(document!.graph.connections).toHaveLength(3);
    expect(document!.graph.connections[2]).toEqual({
      sourceNodeId: pastedSource.id, targetNodeId: pastedFiddler.id, condition: 'has_records',
    });
    expect(document!.components[4].settings.input_paths).toEqual([`node:${pastedSource.id}`]);
    expect(document!.components[4].settings.append_columns).toEqual([{ source_id: pastedSource.id }]);
    state.undo();
    expect(useWorkspace.getState().document!.graph.nodes).toHaveLength(3);
    expect(useWorkspace.getState().selectedIds).toEqual([]);
  });

  it('duplicates independent settings and IDs without duplicating edges', () => {
    useWorkspace.getState().add(excel);
    useWorkspace.getState().duplicate();
    useWorkspace.getState().edit((d) => {
      d.components[1].settings.sheet_name = 'Copy';
    });
    const d = useWorkspace.getState().document!;
    expect(d.components[0].settings.sheet_name).toBe('Orders');
    expect(d.components[0].id).not.toBe(d.components[1].id);
    expect(d.graph.nodes[0].id).not.toBe(d.graph.nodes[1].id);
    expect(d.graph.connections).toEqual([]);
  });
  it('deletes multiple nodes and restores their settings and connections with one undo', () => {
    useWorkspace.getState().add(excel);
    useWorkspace.getState().add(excel);
    const ids = useWorkspace.getState().document!.graph.nodes.map(node => node.id);
    useWorkspace.getState().selectMany(ids);
    useWorkspace
      .getState()
      .edit((d) =>
        d.graph.connections.push({
          sourceNodeId: d.graph.nodes[0].id,
          targetNodeId: d.graph.nodes[1].id,
        }),
      );
    useWorkspace.getState().remove();
    expect(useWorkspace.getState().document!.graph.connections).toHaveLength(0);
    useWorkspace.getState().undo();
    expect(useWorkspace.getState().document!.graph.connections).toHaveLength(1);
    expect(useWorkspace.getState().document!.components).toHaveLength(2);
    useWorkspace.getState().redo();
    expect(useWorkspace.getState().document!.components).toHaveLength(0);
  });
  it('allows branches and merges while rejecting duplicates and cycles', () => {
    for (let i = 0; i < 3; i++) useWorkspace.getState().add(excel);
    useWorkspace
      .getState()
      .edit((d) =>
        d.graph.connections.push(
          { sourceNodeId: d.graph.nodes[0].id, targetNodeId: d.graph.nodes[1].id },
          { sourceNodeId: d.graph.nodes[1].id, targetNodeId: d.graph.nodes[2].id },
        ),
      );
    const d = useWorkspace.getState().document!,
      [a, b, c] = d.graph.nodes;
    expect(connectionError(d, a.id, c.id)).toBeNull();
    expect(connectionError(d, a.id, b.id)).toContain('already connected');
    expect(connectionError(d, c.id, b.id)).toContain('cycle');
    expect(connectionError(d, c.id, a.id)).toContain('cycle');
  });
});
