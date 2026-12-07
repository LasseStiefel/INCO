import type { GraphNode, Run, RunEvent, Workflow } from './types';

export type NodeLiveStatus = 'idle' | 'queued' | 'running' | 'waiting' | 'completed' | 'failed' | 'cancelled' | 'skipped';
export type EdgeLiveStatus = 'idle' | 'pending' | 'selected' | 'active' | 'waiting' | 'completed' | 'failed' | 'blocked' | 'skipped';
export type NodeLiveState = { status: NodeLiveStatus; elapsedSeconds?: number; message?: string; gateOpen?: boolean; data?: RunEvent['data']; startCountdownSeconds?: number };
export type EdgeLiveState = { status: EdgeLiveStatus; message?: string };

const edgeKey = (source: string, target: string) => `${source}:${target}`;
const elapsed = (from: string | undefined, to: string | undefined, now: number) => {
  if (!from) return undefined;
  const start = Date.parse(from);
  const end = to ? Date.parse(to) : now;
  return Number.isFinite(start) && Number.isFinite(end) ? Math.max(0, Math.floor((end - start) / 1000)) : undefined;
};

function nodeState(node: GraphNode, run: Run | null | undefined, events: RunEvent[], planned: boolean, now: number, startSchedule: Record<string, string>): NodeLiveState {
  const dueAt = startSchedule[node.id] ? Date.parse(startSchedule[node.id]) : Number.NaN;
  const startCountdownSeconds = Number.isFinite(dueAt) ? Math.max(0, Math.ceil((dueAt - now) / 1000)) : undefined;
  if (!run || !planned) return { status: 'idle', startCountdownSeconds };
  const actionEvents = events.filter(event => event.action);
  const latest = actionEvents.at(-1);
  if (!latest) return { status: run.status === 'running' ? 'queued' : 'idle', startCountdownSeconds };
  const lastByAction = new Map<string, RunEvent>();
  for (const event of actionEvents) lastByAction.set(event.action!, event);
  const enabled = node.actions.filter(action => action.enabled).map(action => lastByAction.get(action.action));
  const statuses = enabled.map(event => event?.status);
  let status: NodeLiveStatus;
  if (statuses.includes('failed')) status = 'failed';
  else if (statuses.includes('cancelled')) status = 'cancelled';
  else if (statuses.includes('waiting')) status = 'waiting';
  else if (statuses.includes('running')) status = 'running';
  else if (enabled.length && statuses.every(value => value === 'completed' || value === 'skipped'))
    status = statuses.includes('completed') ? 'completed' : 'skipped';
  else if (statuses.includes('completed')) status = run.status === 'running' ? 'running' : 'completed';
  else status = latest.status === 'skipped' ? 'skipped' : 'queued';
  const firstStart = actionEvents.find(event => event.status === 'running')?.timestamp;
  const terminal = status === 'completed' || status === 'failed' || status === 'cancelled' || status === 'skipped';
  return {
    status,
    elapsedSeconds: elapsed(firstStart, terminal ? latest.timestamp : run.status === 'running' ? undefined : run.finishedAt, now),
    message: latest.message,
    gateOpen: latest.gateOpen ?? undefined,
    data: run.nodeData?.[node.id] ?? [...events].reverse().find(event => event.data)?.data,
    startCountdownSeconds,
  };
}

export function createRunView(
  nodes: GraphNode[], connections: Workflow['graph']['connections'], run: Run | null | undefined, now = Date.now(), startSchedule: Record<string, string> = {},
) {
  const nodeEvents = new Map<string, RunEvent[]>();
  const edgeEvents = new Map<string, RunEvent>();
  for (const event of run?.events ?? []) {
    if (event.sourceNodeId && event.targetNodeId)
      edgeEvents.set(edgeKey(event.sourceNodeId, event.targetNodeId), event);
    else if (event.nodeId)
      nodeEvents.set(event.nodeId, [...(nodeEvents.get(event.nodeId) ?? []), event]);
  }
  const planned = new Set(run?.plannedNodeIds ?? []);
  const nodeStates = new Map(nodes.map(node => [node.id,
    nodeState(node, run, nodeEvents.get(node.id) ?? [], planned.has(node.id) || (!run?.plannedNodeIds && nodeEvents.has(node.id)), now, startSchedule)]));
  const edgeStates = new Map(connections.map(connection => {
    const key = edgeKey(connection.sourceNodeId, connection.targetNodeId);
    const event = edgeEvents.get(key);
    const target = nodeStates.get(connection.targetNodeId)?.status;
    let status: EdgeLiveStatus = run && planned.has(connection.sourceNodeId) && planned.has(connection.targetNodeId) ? 'pending' : 'idle';
    if (event) {
      if (event.status === 'selected')
        status = target === 'completed' ? 'completed' : target === 'failed' ? 'failed' :
          target === 'waiting' ? 'waiting' : target === 'running' ? 'active' : 'selected';
      else if (['skipped', 'blocked', 'failed'].includes(event.status)) status = event.status as EdgeLiveStatus;
    }
    return [key, { status, message: event?.message } satisfies EdgeLiveState];
  }));
  return { nodeStates, edgeStates };
}

export function formatElapsed(seconds: number | undefined) {
  if (seconds === undefined) return '';
  const hours = Math.floor(seconds / 3600);
  const minutes = Math.floor((seconds % 3600) / 60);
  const remainder = seconds % 60;
  return hours ? `${hours}:${String(minutes).padStart(2, '0')}:${String(remainder).padStart(2, '0')}`
    : `${String(minutes).padStart(2, '0')}:${String(remainder).padStart(2, '0')}`;
}
