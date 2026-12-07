import { create } from 'zustand';
import type { Definition, Workflow } from './types';

interface State {
  document: Workflow | null;
  selected: string | null;
  dirty: boolean;
  past: Workflow[];
  future: Workflow[];
  load: (document: Workflow) => void;
  select: (id: string | null) => void;
  edit: (change: (draft: Workflow) => void, checkpoint?: boolean) => void;
  checkpoint: () => void;
  undo: () => void;
  redo: () => void;
  add: (definition: Definition, position?: { x: number; y: number }) => void;
  duplicate: () => void;
  remove: () => void;
}
const copy = <T>(value: T): T => structuredClone(value);
export const useWorkspace = create<State>((set, get) => ({
  document: null,
  selected: null,
  dirty: false,
  past: [],
  future: [],
  load: (document) => set({ document, dirty: false, past: [], future: [] }),
  select: (selected) => set({ selected }),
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
    set({ document: next, past: [...past, document], future: future.slice(1), dirty: true });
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
    const { document, selected } = get();
    const source = document?.graph.nodes.find((n) => n.id === selected);
    if (!source || !document) return;
    const component = document.components.find((c) => c.id === source.connectorId)!;
    const id = crypto.randomUUID(),
      connectorId = crypto.randomUUID();
    get().edit((draft) => {
      draft.components.push({
        ...copy(component),
        id: connectorId,
        name: component.name + ' copy',
      });
      draft.graph.nodes.push({
        ...copy(source),
        id,
        connectorId,
        x: source.x + 60,
        y: source.y + 80,
      });
    });
    get().select(id);
  },
  remove: () => {
    const { selected } = get();
    get().edit((draft) => {
      const node = draft.graph.nodes.find((n) => n.id === selected);
      draft.graph.nodes = draft.graph.nodes.filter((n) => n.id !== selected);
      draft.components = draft.components.filter((c) => c.id !== node?.connectorId);
      draft.graph.connections = draft.graph.connections.filter(
        (e) => e.sourceNodeId !== selected && e.targetNodeId !== selected,
      );
    });
    set({ selected: null });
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
