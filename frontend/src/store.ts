import { create } from 'zustand';
import type { Component, Definition, GraphNode, JsonFiddlerSettings, Workflow } from './types';

type NodeClipboard = {
  entries: { node: GraphNode; component: Component }[];
  connections: Workflow['graph']['connections'];
  offset: number;
};

interface State {
  document: Workflow | null;
  selected: string | null;
  selectedIds: string[];
  clipboard: NodeClipboard | null;
  dirty: boolean;
  past: Workflow[];
  future: Workflow[];
  load: (document: Workflow) => void;
  select: (id: string | null) => void;
  selectMany: (ids: Iterable<string>) => void;
  edit: (change: (draft: Workflow) => void, checkpoint?: boolean) => void;
  checkpoint: () => void;
  undo: () => void;
  redo: () => void;
  add: (definition: Definition, position?: { x: number; y: number }) => void;
  duplicate: () => void;
  copyNodes: () => void;
  pasteNodes: () => void;
  remove: () => void;
}
const copy = <T>(value: T): T => structuredClone(value);
const selection = (selectedIds: string[]) => ({
  selectedIds,
  selected: selectedIds.length === 1 ? selectedIds[0] : null,
});
const keepSelection = (document: Workflow, selectedIds: string[]) =>
  selection(selectedIds.filter(id => document.graph.nodes.some(node => node.id === id)));

function captureNodes(document: Workflow | null, ids: string[]): NodeClipboard | null {
  if (!document || !ids.length) return null;
  const selectedIds = new Set(ids);
  const entries = document.graph.nodes.flatMap(node => {
    if (!selectedIds.has(node.id)) return [];
    const component = document.components.find(item => item.id === node.connectorId);
    return component ? [{ node, component }] : [];
  });
  if (!entries.length) return null;
  const capturedIds = new Set(entries.map(({ node }) => node.id));
  const connections = document.graph.connections.filter(edge =>
    capturedIds.has(edge.sourceNodeId) && capturedIds.has(edge.targetNodeId));
  return copy({ entries, connections, offset: 1 });
}

function insertNodes(state: State, clipboard: NodeClipboard) {
  const { entries, connections, offset } = copy(clipboard);
  const nodeIds = new Map(entries.map(({ node }) => [node.id, crypto.randomUUID()]));
  state.edit(draft => {
    for (const { node, component } of entries) {
      const id = crypto.randomUUID();
      if (component.type === 'json_fiddler') {
        const settings = component.settings as Partial<JsonFiddlerSettings>;
        if (Array.isArray(settings.input_paths)) settings.input_paths = settings.input_paths.map(path => {
          const replacement = /^node:/i.test(path) && nodeIds.get(path.slice(5));
          return replacement ? `node:${replacement}` : path;
        });
        if (Array.isArray(settings.append_columns)) {
          for (const mapping of settings.append_columns)
            mapping.source_id = nodeIds.get(mapping.source_id) ?? mapping.source_id;
        }
      }
      draft.components.push({ ...component, id, name: component.name + ' copy' });
      draft.graph.nodes.push({
        ...node, id: nodeIds.get(node.id)!, connectorId: id,
        x: node.x + 60 * offset, y: node.y + 80 * offset,
      });
    }
    draft.graph.connections.push(...connections.map(edge => ({
      ...edge, sourceNodeId: nodeIds.get(edge.sourceNodeId)!, targetNodeId: nodeIds.get(edge.targetNodeId)!,
    })));
  });
  state.selectMany(nodeIds.values());
}

export const useWorkspace = create<State>((set, get) => ({
  document: null,
  ...selection([]),
  clipboard: null,
  dirty: false,
  past: [],
  future: [],
  load: (document) => set(state => ({ document, dirty: false, past: [], future: [], ...keepSelection(document, state.selectedIds) })),
  select: (id) => set(selection(id === null ? [] : [id])),
  selectMany: (ids) => set(selection([...ids])),
  checkpoint: () => {
    const { document, past } = get();
    if (document) set({ past: [...past.slice(-99), copy(document)], future: [] });
  },
  edit: (change, checkpoint = true) => {
    const { document } = get();
    if (!document) return;
    if (checkpoint) get().checkpoint();
    const draft = copy(document);
    change(draft);
    set({ document: draft, dirty: true });
  },
  undo: () => {
    const { past, future, document } = get();
    if (!past.length || !document) return;
    const previous = copy(past[past.length - 1]);
    previous.revision = document.revision;
    set({
      document: previous,
      ...keepSelection(previous, get().selectedIds),
      past: past.slice(0, -1),
      future: [document, ...future],
      dirty: true,
    });
  },
  redo: () => {
    const { past, future, document } = get();
    if (!future.length || !document) return;
    const next = copy(future[0]);
    next.revision = document.revision;
    set({ document: next, ...keepSelection(next, get().selectedIds), past: [...past, document], future: future.slice(1), dirty: true });
  },
  add: (definition, position) => {
    const id = crypto.randomUUID(),
      connectorId = crypto.randomUUID();
    get().edit((draft) => {
      const count = draft.components.filter((c) => c.type === definition.type).length;
      draft.components.push({
        id: connectorId,
        name: definition.displayName + (count ? ` ${count + 1}` : ''),
        type: definition.type,
        enabled: true,
        lastUpdate: 'Never',
        settings: copy(definition.defaults),
      });
      draft.graph.nodes.push({
        id,
        connectorId,
        x: position?.x ?? count * 340,
        y: position?.y ?? 100,
        actions: definition.actions.map((a) => ({
          action: a.key,
          enabled: a.defaultEnabled,
          outputPath: ['save_json', 'create_pdf'].includes(a.key) ? definition.defaultOutputPath : '',
          outputMode: a.key === 'save_json' ? 'create' : 'overwrite',
        })),
      });
    });
    get().select(id);
  },
  duplicate: () => {
    const state = get();
    const clipboard = captureNodes(state.document, state.selectedIds);
    if (clipboard) insertNodes(state, clipboard);
  },
  copyNodes: () => {
    const { document, selectedIds } = get();
    const clipboard = captureNodes(document, selectedIds);
    if (clipboard) set({ clipboard });
  },
  pasteNodes: () => {
    const state = get();
    if (!state.clipboard || !state.document) return;
    insertNodes(state, state.clipboard);
    set({ clipboard: { ...state.clipboard, offset: state.clipboard.offset + 1 } });
  },
  remove: () => {
    const { selectedIds } = get();
    if (!selectedIds.length) return;
    const ids = new Set(selectedIds);
    get().edit((draft) => {
      const removedComponents = new Set(draft.graph.nodes.filter(node => ids.has(node.id)).map(node => node.connectorId));
      draft.graph.nodes = draft.graph.nodes.filter(node => !ids.has(node.id));
      draft.components = draft.components.filter(component => !removedComponents.has(component.id));
      draft.graph.connections = draft.graph.connections.filter(
        edge => !ids.has(edge.sourceNodeId) && !ids.has(edge.targetNodeId),
      );
    });
    set(selection([]));
  },
}));

export function connectionError(document: Workflow, source: string, target: string): string | null {
  const targetNode = document.graph.nodes.find(node => node.id === target);
  if (document.components.some(component => component.id === targetNode?.connectorId && component.type === 'start'))
    return 'Start nodes cannot have incoming connections.';
  if (source === target) return 'A node cannot connect to itself.';
  const edges = document.graph.connections;
  if (edges.some((edge) => edge.sourceNodeId === source && edge.targetNodeId === target))
    return 'These nodes are already connected.';
  const visited = new Set<string>();
  const pending = [target];
  while (pending.length) {
    const current = pending.pop()!;
    if (current === source) return 'This connection would create a cycle.';
    if (visited.has(current)) continue;
    visited.add(current);
    pending.push(...edges.filter((edge) => edge.sourceNodeId === current).map((edge) => edge.targetNodeId));
  }
  return null;
}
