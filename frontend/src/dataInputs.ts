import type { Definition, Run, Workflow } from './types';

export function fiddlerInputStreams(document: Workflow, nodeId: string, catalog: Definition[], run?: Run | null) {
  const nodes = new Map(document.graph.nodes.map(node => [node.id, node]));
  const components = new Map(document.components.map(component => [component.id, component]));
  const definitions = new Map(catalog.map(definition => [definition.type, definition]));
  const memo = new Map<string, string[]>();
  const inputs = (id: string): string[] => [...new Set(document.graph.connections
    .filter(edge => edge.targetNodeId === id).flatMap(edge => outputs(edge.sourceNodeId)))];
  function outputs(id: string): string[] {
    const cached = memo.get(id);
    if (cached) return cached;
    memo.set(id, []);
    const node = nodes.get(id);
    const component = node && components.get(node.connectorId);
    if (!node || !component?.enabled) return [];
    const actions = definitions.get(component.type)?.actions ?? [];
    const behavior = node.actions.filter(action => action.enabled)
      .map(action => actions.find(item => item.key === action.action)?.dataBehavior?.toLowerCase());
    const incoming = inputs(id);
    const producesData = behavior.includes('source') ||
      (incoming.length > 0 && (behavior.includes('transform') || behavior.includes('merge')));
    const result = producesData || incoming.length === 1 ? [id] : incoming;
    memo.set(id, result);
    return result;
  }
  return inputs(nodeId).map(id => {
    const name = components.get(nodes.get(id)?.connectorId ?? '')?.name ?? id;
    const sample = run?.nodeData?.[id];
    let columns: string[] = [];
    if (sample && !sample.previewTruncated) {
      try {
        const table = JSON.parse(sample.preview)?.table;
        if (Array.isArray(table)) columns = Object.keys(table[0] ?? {});
      } catch { /* Column names can still be entered manually. */ }
    }
    return { id, name, columns };
  });
}

export function incomingSources(document: Workflow | null | undefined, componentId: string) {
  if (!document) return [];
  const node = document.graph.nodes.find(n => n.connectorId === componentId);
  if (!node) return [];
  const incomingNodeIds = new Set(document.graph.connections
    .filter(edge => edge.targetNodeId === node.id)
    .map(edge => edge.sourceNodeId));
  return document.graph.nodes.filter(sourceNode => incomingNodeIds.has(sourceNode.id))
    .flatMap(sourceNode => {
      const source = document.components.find(component => component.id === sourceNode.connectorId);
      return source && source.type !== 'start' ? [{ id: sourceNode.id, name: source.name }] : [];
    });
}

// Data Fiddler selects among named inputs accumulated through control nodes.
export function upstreamSources(document: Workflow | null | undefined, componentId: string) {
  if (!document) return [];
  const node = document.graph.nodes.find(n => n.connectorId === componentId);
  const visited = new Set<string>();
  const visit = (id: string) => {
    const current = document.graph.nodes.find(item => item.id === id);
    const currentComponent = current && document.components.find(item => item.id === current.connectorId);
    // Data Fiddler consumes named workflow inputs and emits one new envelope.
    if (currentComponent?.type === 'json_fiddler') return;
    for (const edge of document.graph.connections.filter(e => e.targetNodeId === id)) {
      if (visited.has(edge.sourceNodeId)) continue;
      visited.add(edge.sourceNodeId);
      visit(edge.sourceNodeId);
    }
  };
  if (node) visit(node.id);
  return document.graph.nodes.filter(n => n.id !== node?.id && visited.has(n.id))
    .flatMap(n => {
      const source = document.components.find(c => c.id === n.connectorId);
      return source && source.type !== 'start' ? [{ id: n.id, name: source.name }] : [];
    });
}

// Identify graph joins for multi-input component UI.
export function hasUpstreamMerge(document: Workflow | null | undefined, componentId: string) {
  if (!document) return false;
  const node = document.graph.nodes.find(item => item.connectorId === componentId);
  if (!node) return false;
  const visited = new Set<string>();
  const visit = (nodeId: string): boolean => {
    if (!visited.add(nodeId)) return false;
    const incoming = document.graph.connections.filter(edge => edge.targetNodeId === nodeId);
    if (incoming.length > 1) return true;
    return incoming.some(edge => {
      const source = document.graph.nodes.find(item => item.id === edge.sourceNodeId);
      const component = source && document.components.find(item => item.id === source.connectorId);
      if (component?.type === 'json_fiddler') return false;
      return visit(edge.sourceNodeId);
    });
  };
  return visit(node.id);
}
