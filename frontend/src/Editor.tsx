import { createPortal } from 'react-dom';
import { nodeSummary } from './NodeSettings';
import { useCallback, useEffect, useRef, useState, type MouseEvent as ReactMouseEvent, type ReactNode } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from './api';
import { fiddlerInputStreams } from './dataInputs';
import {
  Background,
  Handle,
  MiniMap,
  Position,
  ReactFlow,
  ReactFlowProvider,
  SelectionMode,
  useReactFlow,
  useStore,
  type Node,
  type NodeProps,
} from '@xyflow/react';
import {
  Boxes,
  GridView,
  Magnet,
  Maximize2,
  Minus,
  Plus,
  Square,
  Search,
  X,
} from './icons';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { connectionError, useWorkspace } from './store';
import { Inspector } from './Fields';
import { ComponentIcon } from './ComponentIcon';
import { NodeRunData } from './NodeRunData';
import { createRunView, formatElapsed, type NodeLiveState, type EdgeLiveStatus } from './runView';
import type { Component, Definition, GraphNode, Run } from './types';
import './editor.css';

const conditionLabel = (condition: string) => ({
  branch_true: 'True',
  branch_false: 'False',
  has_records: 'Has rows',
  no_records: 'No rows',
  field_equals: 'Column equals',
  field_not_equals: 'Column differs',
}[condition] ?? condition);
const libraryGroups = [
  { category: 'connector', label: 'Connectors' },
  { category: 'system', label: 'System' },
  { category: 'tool', label: 'Tools' },
  { category: 'advanced', label: 'Advanced' },
] as const;
const minCanvasZoom = 0.2;
const maxCanvasZoom = 1.5;
const nodeSnapSpacing = 20;
const nodeSnapGrid: [number, number] = [nodeSnapSpacing, nodeSnapSpacing];
type ViewPreferences = { snapToNode: boolean | null; snapToGrid: boolean | null };

const componentDescriptions: Record<string, string> = {
  create_pdf: 'Create a PDF table from workflow records',
  data_checker: 'Validate incoming records',
  save_json: 'Save workflow records to a file',
  read_data: 'Read records from a file',
  gate: 'Open a branch when data checks pass',
  branch: 'Route records based on conditions',
  start: 'Start a workflow manually or on a schedule',
  excel: 'Read spreadsheet records',
  adx: 'Query your data cluster',
  json_fiddler: 'Shape, filter, and merge table data',
  debug: 'Print messages and pause a branch',
  sql: 'Query a database into records',
  api: 'Call a REST or SOAP service',
  python: 'Run Python code on workflow records',
  typescript: 'Run TypeScript code on workflow records',
  runpltsim: 'Run a Siemens Plant Simulation model',
};

type ComponentNode = Node<
  {
    component: Component;
    definition: Definition;
    model: GraphNode;
    live: NodeLiveState;
    running: boolean;
    onRun: () => void;
    onStop: () => void;
    onRetry?: () => void;
    configuring?: boolean;
    retryPending: boolean;
    awaitingRetry: boolean;
    canStopRecurringRun: boolean;
    onToggleAction: (action: string) => void;
    sourceLabels: string[];
    startCountdownSeconds?: number;
  },
  'component'
>;
function ComponentCard({ data, selected }: NodeProps<ComponentNode>) {
  const { component, definition, model, live, running, sourceLabels, canStopRecurringRun } = data;
  const status = live.status;
  const [summaryLabel, summaryValue] = nodeSummary(component, model, definition);
  return (
    <>
    <Card
      role="article"
      className={`component-card ${component.type === 'branch' ? 'branch-card' : ''} live-${status} ${live.gateOpen === false ? 'gate-closed' : ''} ${selected ? 'selected' : ''} ${!component.enabled ? 'disabled' : ''}`}
      title={live.message}
    >
      {component.type !== 'start' && <Handle type="target" position={Position.Left} id="sequence-in" title={definition.acceptsData === false ? "Execution input" : "Execution and records input"} />}
      <div className="component-top">
        {component.type === 'start' ? (
          <Button
            type="button"
            variant={canStopRecurringRun ? 'destructive' : 'default'}
            size="icon"
            aria-label={canStopRecurringRun ? `Stop recurring run from ${component.name}` : `Start flow from ${component.name}`}
            title={canStopRecurringRun ? 'Stop this recurring run' : `Start flow from ${component.name}`}
            className={`type-mark start-trigger nodrag ${canStopRecurringRun ? 'stop-recurring' : ''}`}
            disabled={(running && !canStopRecurringRun) || !component.enabled}
            onClick={(event) => {
              event.stopPropagation();
              if (canStopRecurringRun) data.onStop();
              else data.onRun();
            }}
          >
            {canStopRecurringRun ? <Square size={15} fill="currentColor" /> : <ComponentIcon type={component.type} />}
          </Button>
        ) : (
          <div className="type-mark"><ComponentIcon type={component.type} /></div>
        )}
        <div className="component-title">
          <strong>{component.name}</strong>
          <small className="node-type-label">{definition.displayName}</small>
        </div>
      </div>
        <div className="component-body">
          <dl className="node-config-summary"><div><dt>{summaryLabel}</dt><dd title={summaryValue}>{summaryValue}</dd></div></dl>
          {definition.actions.length > 1 && <div className="node-actions">
            {model.actions.map((action) => (
              <Button type="button" variant={action.enabled ? 'secondary' : 'outline'} size="xs" className={`action-chip nodrag ${action.enabled ? 'enabled' : ''}`} key={action.action}
                disabled={running || !component.enabled}
                aria-pressed={action.enabled}
                aria-label={`${action.enabled ? 'Disable' : 'Enable'} ${definition.actions.find((a) => a.key === action.action)?.label ?? action.action}`}
                title={`${action.enabled ? 'Disable' : 'Enable'} this action`}
                onClick={event => { event.stopPropagation(); data.onToggleAction(action.action); }}>
                <span className={'action-dot ' + (action.enabled ? 'enabled' : '')} />
                <span>{definition.actions.find((a) => a.key === action.action)?.label ?? action.action}</span>
              </Button>
            ))}
          </div>}
        </div>
      <div className="component-bottom">
        <Badge variant="secondary" className="node-status-badge">
          <span className={'status-dot ' + status} />
          <span className={`live-status ${component.type === 'start' && live.startCountdownSeconds !== undefined ? 'start-countdown' : ''}`}>{component.type === 'start' && live.startCountdownSeconds !== undefined ? `Next run in ${formatElapsed(live.startCountdownSeconds)}` : live.gateOpen !== undefined ? live.gateOpen ? 'Open' : 'Closed' : status === 'idle' ? 'Ready' : data.awaitingRetry ? 'Waiting for retry' : status === 'queued' ? 'Waiting' : status}</span>
        </Badge>
        <span className="live-timer">{formatElapsed(live.elapsedSeconds)}</span>
        <div className="node-data-slot">
          {live.data && <NodeRunData name={component.name} data={live.data} sourceLabels={sourceLabels} />}
        </div>
      </div>
      {component.type === 'branch' ? <>
        <span className="branch-port-label" style={{ top: '36%' }}>True</span>
        <Handle type="source" position={Position.Right} id="branch_true" aria-label="True output" title="True output" style={{ top: '36%' }} />
        <span className="branch-port-label" style={{ top: '64%' }}>False</span>
        <Handle type="source" position={Position.Right} id="branch_false" aria-label="False output" title="False output" style={{ top: '64%' }} />
      </> : <Handle type="source" position={Position.Right} id="sequence-out" title="Execution and records output" />}
    </Card>
    {data.onRetry && (
      <Button
        type="button"
        size="sm"
        variant="outline"
        className="node-retry nodrag nopan"
        disabled={data.retryPending}
        onClick={event => {
          event.stopPropagation();
          data.onRetry?.();
        }}
      >
        {data.configuring ? 'Configure connector' : 'Retry node and continue run'}
      </Button>
    )}
    </>
  );
}
const nodeTypes = { component: ComponentCard };

function CanvasZoom() {
  const { zoomIn, zoomOut } = useReactFlow();
  const zoom = useStore(state => state.transform[2]);

  return (
    <div className="button-row" role="group" aria-label="Zoom controls">
      <Button type="button" variant="ghost" size="icon" title="Zoom in" aria-label="Zoom in" disabled={zoom >= maxCanvasZoom} onClick={() => void zoomIn()}>
        <Plus size={15} />
      </Button>
      <Button type="button" variant="ghost" size="icon" title="Zoom out" aria-label="Zoom out" disabled={zoom <= minCanvasZoom} onClick={() => void zoomOut()}>
        <Minus size={15} />
      </Button>
    </div>
  );
}

type EditorProps = {
  layout: { paletteWidth: number; inspectorWidth: number };
  onPanelWidth: (panel: 'paletteWidth' | 'inspectorWidth', width: number | ((current: number) => number)) => void;
  active: boolean;
  catalog: Definition[];
  run?: Run | null;
  startSchedule?: Record<string, string>;
  onRun: (id?: string) => void;
  onSaveConnector: (component: Component) => Promise<void>;
  onRetryNode: (nodeId: string) => Promise<void>;
  saving: boolean;
  onStop: () => void;
  notify: (message: string) => void;
  workflowControls: HTMLElement | null;
  canvasSettings: HTMLElement | null;
  toolbarActions: ReactNode;
  runOutputToggle: ReactNode;
};

export function Editor(props: EditorProps) {
  return (
    <ReactFlowProvider>
      <Canvas {...props} />
    </ReactFlowProvider>
  );
}
function Canvas({
  layout,
  onPanelWidth,
  active,
  catalog,
  run,
  startSchedule,
  onRun,
  onSaveConnector,
  onRetryNode,
  saving,
  onStop,
  notify,
  workflowControls,
  canvasSettings,
  toolbarActions,
  runOutputToggle,
}: EditorProps) {
  const workspace = useQuery({ queryKey: ['workspace'], queryFn: () => api<{ path: string }>('/workspace') });
  const { document, selected, selectedIds, select, selectMany, edit, add, checkpoint } = useWorkspace();
  const [search, setSearch] = useState('');
  const [palette, setPalette] = useState(() => !window.matchMedia('(max-width: 600px)').matches);
  const paletteToggle = useRef<HTMLButtonElement>(null);
  const restorePaletteToggleFocus = useRef(false);
  useEffect(() => {
    if (!restorePaletteToggleFocus.current) return;
    restorePaletteToggleFocus.current = false;
    paletteToggle.current?.focus();
  }, [palette]);

  const togglePalette = () => {
    restorePaletteToggleFocus.current = true;
    setPalette(!palette);
  };

  const { paletteWidth, inspectorWidth } = layout;
  const setPaletteWidth = (width: number | ((current: number) => number)) => onPanelWidth('paletteWidth', width);
  const paletteDrag = useRef<{ x: number; width: number } | null>(null);
  const [selectedEdge, setSelectedEdge] = useState<string | null>(null);
  const [previousSnapMode] = useState(() => {
    try { return window.localStorage.getItem('simbridge-snap-to-node') !== 'false'; }
    catch { return true; }
  });
  const queryClient = useQueryClient();
  const retryNode = useMutation({
    mutationFn: async ({ nodeId, retrySaved = false }: { nodeId: string; retrySaved?: boolean }) => {
      if (!retrySaved) return onRetryNode(nodeId);
      const retry = run?.nodeRetries?.find(item => item.nodeId === nodeId);
      if (!run || !retry) throw new Error('This node is no longer waiting for retry.');
      await api(`/runs/${run.id}/node-retries/${retry.id}`, 'POST');
    },
    onSettled: () => queryClient.invalidateQueries({ queryKey: ['run'] }),
  });
  const viewPreferences = useQuery({
    queryKey: ['view-preferences'],
    queryFn: () => api<ViewPreferences>('/view-preferences'),
  });
  const saveSnapMode = useMutation({
    mutationFn: (preferences: Partial<ViewPreferences>) => api<ViewPreferences>('/view-preferences', 'PUT', preferences),
    onSuccess: preferences => {
      queryClient.setQueryData(['view-preferences'], preferences);
      try {
        if (preferences.snapToNode !== null) window.localStorage.setItem('simbridge-snap-to-node', String(preferences.snapToNode));
      }
      catch { /* The workspace preference was already saved. */ }
    },
    onError: error => notify(`Could not save snap mode. ${error.message}`),
  });
  const snapToNode = viewPreferences.data?.snapToNode ?? previousSnapMode;
  const snapToGrid = viewPreferences.data?.snapToGrid ?? true;
  const setInspectorWidth = (width: number | ((current: number) => number)) => onPanelWidth('inspectorWidth', width);
  const [settingsNodeId, setSettingsNodeId] = useState<string | null>(null);
  const [measurements, setMeasurements] = useState<
    Record<string, { width: number; height: number }>
  >({});
  const { screenToFlowPosition, fitView, getViewport, setViewport } = useReactFlow();
  const canvas = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const host = canvas.current;
    if (!active || !host || !selected || viewPreferences.isPending || !snapToNode) return;
    let frame = 0;
    const reveal = () => {
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(() => {
        const node = host.querySelector(`.react-flow__node[data-id="${CSS.escape(selected)}"]`);
        if (!node) return;
        const bounds = host.getBoundingClientRect();
        const card = node.getBoundingClientRect();
        const shift = (start: number, end: number, low: number, high: number) => {
          if (end - start > high - low) {
            return start > low ? low - start : end < high ? high - end : 0;
          }
          return start < low ? low - start : end > high ? high - end : 0;
        };
        const x = shift(card.left, card.right, bounds.left + 12, bounds.right - 12);
        const y = shift(card.top, card.bottom, bounds.top + 12, bounds.bottom - 42);
        if (x || y) {
          const viewport = getViewport();
          void setViewport({ ...viewport, x: viewport.x + x, y: viewport.y + y });
        }
      });
    };
    const observer = new ResizeObserver(reveal);
    observer.observe(host);
    const selectedNode = host.querySelector(`.react-flow__node[data-id="${CSS.escape(selected)}"]`);
    if (selectedNode) observer.observe(selectedNode);
    reveal();
    return () => { observer.disconnect(); cancelAnimationFrame(frame); };
  }, [active, getViewport, selected, setViewport, snapToNode, viewPreferences.isPending]);
  const running = run?.status === 'running';
  const [compact, setCompact] = useState(() => matchMedia('(max-width: 1150px)').matches);
  useEffect(() => {
    const media = matchMedia('(max-width: 1150px)');
    const update = () => setCompact(media.matches);
    media.addEventListener('change', update);
    return () => media.removeEventListener('change', update);
  }, []);
  const showPalette = palette && !(compact && running);
  useEffect(() => {
    if (!active || !selectedEdge) return;
    const removeSelectedEdge = (event: KeyboardEvent) => {
      if (event.key !== 'Delete' && event.key !== 'Backspace') return;
      if (event.defaultPrevented || running || saving || !(event.target instanceof Element) || !canvas.current?.contains(event.target) ||
          event.target.closest('dialog[open], [role="dialog"], input, textarea, select, button, [contenteditable="true"]')) return;
      event.preventDefault();
      event.stopPropagation();
      edit(d => { d.graph.connections = d.graph.connections.filter(edge => `${edge.sourceNodeId}:${edge.targetNodeId}` !== selectedEdge); });
      setSelectedEdge(null);
    };
    const target = canvas.current;
    target?.addEventListener('keydown', removeSelectedEdge);
    return () => target?.removeEventListener('keydown', removeSelectedEdge);
  }, [active, edit, running, saving, selectedEdge]);
  const [now, setNow] = useState(Date.now);
  const hasScheduledStarts = Object.keys(startSchedule ?? {}).length > 0;
  useEffect(() => {
    if (!running && !hasScheduledStarts) return;
    setNow(Date.now());
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [running, hasScheduledStarts]);
  const startInspectorResize = useCallback(
    (event: ReactMouseEvent<HTMLDivElement>) => {
      event.preventDefault();
      const startX = event.clientX;
      const startWidth = inspectorWidth;

      const onMove = (moveEvent: MouseEvent) => {
        const delta = startX - moveEvent.clientX;
        const nextWidth = Math.min(640, Math.max(260, startWidth + delta));
        setInspectorWidth(nextWidth);
      };

      const onUp = () => {
        window.removeEventListener('mousemove', onMove);
        window.removeEventListener('mouseup', onUp);
      };

      window.addEventListener('mousemove', onMove);
      window.addEventListener('mouseup', onUp);
    },
    [inspectorWidth],
  );
  const position = () => {
    const bounds = canvas.current?.getBoundingClientRect();
    return screenToFlowPosition(bounds
      ? { x: bounds.left + bounds.width / 2, y: bounds.top + bounds.height / 3 }
      : { x: window.innerWidth / 2, y: window.innerHeight / 3 });
  };
  const onConnect = useCallback(
    ({ source, target, sourceHandle }: { source: string; target: string; sourceHandle?: string | null }) => {
      if (running) return;
      const state = useWorkspace.getState();
      const error = connectionError(state.document!, source, target);
      if (error) {
        notify(error);
        return;
      }
      state.edit((d) => d.graph.connections.push({ sourceNodeId: source, targetNodeId: target, condition: sourceHandle === 'branch_true' || sourceHandle === 'branch_false' ? sourceHandle : 'always' }));
    },
    [notify, running],
  );
  const onReconnect = useCallback(
    (oldEdge: { source: string | null; target: string | null }, newConnection: { source: string | null; target: string | null; sourceHandle?: string | null }) => {
      if (running || !oldEdge.source || !oldEdge.target || !newConnection.source || !newConnection.target)
        return;
      const state = useWorkspace.getState();
      const error = connectionError(
        state.document!,
        newConnection.source,
        newConnection.target,
      );
      if (error && (oldEdge.source !== newConnection.source || oldEdge.target !== newConnection.target)) {
        notify(error);
        return;
      }
      const existing = state.document!.graph.connections.find(
        (connection) => connection.sourceNodeId === oldEdge.source && connection.targetNodeId === oldEdge.target,
      );
      state.edit((d) => {
        d.graph.connections = d.graph.connections.filter(
          (connection) =>
            !(
              connection.sourceNodeId === oldEdge.source &&
              connection.targetNodeId === oldEdge.target
            ),
        );
        d.graph.connections.push({
          sourceNodeId: newConnection.source!,
          targetNodeId: newConnection.target!,
          condition: newConnection.sourceHandle === 'branch_true' || newConnection.sourceHandle === 'branch_false'
            ? newConnection.sourceHandle
            : existing?.condition === 'branch_true' || existing?.condition === 'branch_false' ? 'always' : existing?.condition ?? 'always',
          field: existing?.field,
          value: existing?.value,
        });
      });
    },
    [notify, running],
  );
  const selectedComponent = document?.components.find(
    (c) => c.id === document.graph.nodes.find((n) => n.id === selected)?.connectorId,
  );
  const selectedRetry = run?.nodeRetries?.find(item => item.nodeId === selected);
  const selectedDefinition = catalog.find((c) => c.type === selectedComponent?.type);
  if (!document) return null;
  const liveView = createRunView(document.graph.nodes, document.graph.connections, run, now, startSchedule);
  const nodes: ComponentNode[] = document.graph.nodes
    .map<ComponentNode>((model) => {
      const component = document.components.find((c) => c.id === model.connectorId) ?? {
        id: model.connectorId,
        name: 'Missing node definition',
        type: 'unknown',
        enabled: false,
        settings: {},
        lastUpdate: 'Never',
      };
      const definition = catalog.find((c) => c.type === component.type) ?? {
        type: component.type,
        displayName: 'Unresolved component',
        helpText: 'This component definition is unavailable.',
        editorKind: 'schema',
        fields: [],
        actions: [],
        defaults: {},
        defaultOutputPath: '',
      };
      const retry = run?.nodeRetries?.find(item => item.nodeId === model.id);
      return {
        id: model.id,
        type: 'component',
        position: { x: model.x, y: model.y },
        measured: measurements[model.id],
        selected: selectedIds.includes(model.id),
        data: {
          component, definition, model, running, onRun: () => onRun(model.id),
          onStop,
          onRetry: retry ? () => {
            select(model.id);
            if (!retry.configuring) retryNode.mutate({ nodeId: model.id, retrySaved: true });
          } : undefined,
          configuring: retry?.configuring,
          retryPending: retryNode.isPending || saving,
          awaitingRetry: Boolean(retry),
          canStopRecurringRun: Boolean(running && run?.recurring && run.triggerNodeId === model.id),
          sourceLabels: (liveView.nodeStates.get(model.id)?.data?.sources ?? []).map(sourceId => {
            const source = document.graph.nodes.find(node => node.id === sourceId);
            return document.components.find(item => item.id === source?.connectorId)?.name ?? sourceId;
          }),
          startCountdownSeconds: liveView.nodeStates.get(model.id)?.startCountdownSeconds,
          onToggleAction: actionKey => edit(d => {
            const target = d.graph.nodes.find(node => node.id === model.id)?.actions.find(action => action.action === actionKey);
            if (target) target.enabled = !target.enabled;
          }),
          live: liveView.nodeStates.get(model.id) ?? { status: 'idle' },
        },
      };
    })
    .filter((n) => n.data.component && n.data.definition);
  const selectedConnection = document.graph.connections.find(
    (connection) => `${connection.sourceNodeId}:${connection.targetNodeId}` === selectedEdge,
  );
  const visibleCatalog = catalog.filter(definition => {
    const group = libraryGroups.find(item => item.category === (definition.category ?? 'connector'));
    return `${definition.displayName} ${definition.type} ${group?.label ?? ''}`.toLowerCase().includes(search.toLowerCase());
  });
  return (
    <div className="workflow-editor">
      {workflowControls && createPortal(
        <>
          {toolbarActions}
          <CanvasZoom />
          <Button type="button" variant="outline" size="sm" onClick={() => fitView({ padding: 0.2, maxZoom: 1 })}>
            <Maximize2 size={14} /> Fit
          </Button>
        </>,
        workflowControls,
      )}
      {canvasSettings && createPortal(
        <>
          <Button
            type="button"
            variant={snapToNode ? 'secondary' : 'outline'}
            size="sm"
            className={`snap-toggle ${snapToNode ? 'active' : ''}`}
            aria-label="Keep selected node in view"
            aria-pressed={snapToNode}
            title="Keep the selected node visible without changing zoom"
            disabled={viewPreferences.isPending || saveSnapMode.isPending}
            onClick={() => saveSnapMode.mutate({ snapToNode: !snapToNode })}
          >
            <Magnet size={14} /> <span>Keep in view: {snapToNode ? 'On' : 'Off'}</span>
          </Button>
          <Button
            type="button"
            variant={snapToGrid ? 'secondary' : 'outline'}
            size="sm"
            className={`snap-toggle ${snapToGrid ? 'active' : ''}`}
            aria-label="Snap to grid"
            aria-pressed={snapToGrid}
            title={`Snap dragged nodes to a ${nodeSnapSpacing}-unit grid`}
            disabled={viewPreferences.isPending || saveSnapMode.isPending}
            onClick={() => saveSnapMode.mutate({ snapToGrid: !snapToGrid })}
          >
            <GridView size={14} /> <span>Snap to grid: {snapToGrid ? 'On' : 'Off'}</span>
          </Button>
          {runOutputToggle}
        </>,
        canvasSettings,
      )}
      <div className={`editor${compact && running ? ' compact-run' : ''}`}>
        {showPalette && <aside aria-label="Component library" className="palette" style={{ width: paletteWidth }}>
          <div
            className="palette-resizer"
            role="separator"
            aria-label="Resize component library"
            aria-orientation="vertical"
            aria-valuemin={210}
            aria-valuemax={480}
            aria-valuenow={paletteWidth}
            tabIndex={0}
            title="Drag to resize; double-click to reset"
            onPointerDown={(event) => {
              if (event.button !== 0) return;
              event.preventDefault();
              paletteDrag.current = { x: event.clientX, width: paletteWidth };
              event.currentTarget.setPointerCapture(event.pointerId);
            }}
            onPointerMove={(event) => {
              const drag = paletteDrag.current;
              if (drag) setPaletteWidth(Math.min(480, Math.max(210, drag.width + event.clientX - drag.x)));
            }}
            onPointerUp={(event) => {
              paletteDrag.current = null;
              if (event.currentTarget.hasPointerCapture(event.pointerId)) event.currentTarget.releasePointerCapture(event.pointerId);
            }}
            onPointerCancel={() => { paletteDrag.current = null; }}
            onLostPointerCapture={() => { paletteDrag.current = null; }}
            onDoubleClick={() => setPaletteWidth(238)}
            onKeyDown={(event) => {
              if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
                event.preventDefault();
                setPaletteWidth((width) => Math.min(480, Math.max(210, width + (event.key === 'ArrowRight' ? 10 : -10))));
              }
            }}
          />
          <div className="panel-heading">
            Components
            <Button ref={paletteToggle} type="button" variant="ghost" size="icon"
              aria-label="Hide component library" title="Hide component library" onClick={togglePalette}>
              <X size={16} />
            </Button>
          </div>
          <div className="palette-content">
            <label className="palette-search">
              <Search size={15} />
              <Input
                aria-label="Search components"
                placeholder="Search components…"
                value={search}
                onChange={(e) => setSearch(e.target.value)}
              />
            </label>
            {libraryGroups.map(group => {
              const items = visibleCatalog.filter(definition => (definition.category ?? 'connector') === group.category);
              if (!items.length) return null;
              return <div key={group.category} className="library-group">
                <h3 className="section-label">{group.label} <Badge variant="secondary">{items.length}</Badge></h3>
                {items.map((definition) => (
                <Button
                  type="button"
                  variant="ghost"
                  className="palette-item"
                  key={definition.type}
                  disabled={running}
                  draggable={!running}
                  onDragStart={(e) =>
                    e.dataTransfer.setData('application/simbridge-component', definition.type)
                  }
                  onClick={() => add(definition, position())}
                >
                  <span className="type-mark"><ComponentIcon type={definition.type} /></span>
                  <span>
                    <strong>{definition.displayName}</strong>
                    <small>{componentDescriptions[definition.type] ?? 'Run a program and wait for a file'}</small>
                  </span>
                  <Plus size={14} />
                </Button>
                ))}
              </div>;
            })}
            {!visibleCatalog.length && <p className="muted">No components found.</p>}
          </div>
        </aside>}
      <div
        className="canvas"
        ref={canvas}
        onDragOver={(e) => {
          e.preventDefault();
          e.dataTransfer.dropEffect = 'copy';
        }}
        onDrop={(e) => {
          e.preventDefault();
          const definition = catalog.find(
            (c) => c.type === e.dataTransfer.getData('application/simbridge-component'),
          );
          if (definition && !running)
            add(definition, screenToFlowPosition({ x: e.clientX, y: e.clientY }));
        }}
      >
        <ReactFlow
          nodes={nodes}
          edges={document.graph.connections.map((e) => {
            const status: EdgeLiveStatus = liveView.edgeStates.get(`${e.sourceNodeId}:${e.targetNodeId}`)?.status ?? 'idle';
            const colors: Record<EdgeLiveStatus, string> = {
              idle: 'var(--edge)', pending: 'var(--edge)', selected: 'var(--primary)', active: 'var(--running)',
              waiting: 'var(--canvas-warning)', completed: 'var(--success)', failed: 'var(--destructive)', blocked: 'var(--canvas-warning)', skipped: 'var(--edge)',
            };
            return ({
            id: `${e.sourceNodeId}:${e.targetNodeId}`,
            source: e.sourceNodeId,
            target: e.targetNodeId,
            sourceHandle: e.condition === 'branch_true' || e.condition === 'branch_false' ? e.condition : 'sequence-out',
            targetHandle: 'sequence-in',
            selected: selectedEdge === `${e.sourceNodeId}:${e.targetNodeId}`,
            label: e.condition && e.condition !== 'always' ? conditionLabel(e.condition) : undefined,
            animated: status === 'active' || status === 'waiting',
            className: `flow-edge flow-edge-${status}${selectedEdge === `${e.sourceNodeId}:${e.targetNodeId}` ? ' flow-edge-selected' : ''}`,
            style: { stroke: colors[status], strokeWidth: status === 'idle' || status === 'pending' || status === 'skipped' ? 2 : 3,
              strokeDasharray: status === 'skipped' || status === 'blocked' ? '5 5' : undefined },
          }); })}
          nodeTypes={nodeTypes}
          onNodeClick={(event, node) => {
            if (!event.shiftKey) select(node.id);
            setSelectedEdge(null);
            setSettingsNodeId(null);
          }}
          onNodeDoubleClick={(event, node) => {
            if (event.shiftKey) return;
            select(node.id);
            setSelectedEdge(null);
            setSettingsNodeId(node.id);
          }}
          onPaneClick={() => {
            select(null);
            setSelectedEdge(null);
          }}
          onEdgeClick={(_, edge) => {
            setSelectedEdge(edge.id);
            select(null);
          }}
          onNodeDragStart={() => checkpoint()}
          onNodesChange={(changes) => {
            const selections = changes.filter(change => change.type === 'select');
            if (selections.length) {
              const next = new Set(useWorkspace.getState().selectedIds);
              for (const change of selections) {
                if (change.selected) next.add(change.id);
                else next.delete(change.id);
              }
              selectMany(next);
              setSelectedEdge(null);
            }
            const dimensions = changes.filter((c) => c.type === 'dimensions' && c.dimensions);
            if (dimensions.length)
              setMeasurements((previous) => {
                const next = { ...previous };
                let changed = false;
                for (const change of dimensions) {
                  if (
                    change.type === 'dimensions' &&
                    change.dimensions &&
                    (previous[change.id]?.width !== change.dimensions.width ||
                      previous[change.id]?.height !== change.dimensions.height)
                  ) {
                    next[change.id] = change.dimensions;
                    changed = true;
                  }
                }
                return changed ? next : previous;
              });
            const positions = changes.filter((c) => c.type === 'position');
            if (positions.length && !running)
              edit((d) => {
                for (const change of positions) {
                  if (change.type === 'position' && change.position) {
                    const n = d.graph.nodes.find((n) => n.id === change.id);
                    if (n) {
                      n.x = change.position.x;
                      n.y = change.position.y;
                    }
                  }
                }
              }, false);
          }}
          onConnect={onConnect}
          onReconnect={onReconnect}
          connectionRadius={80}
          nodesDraggable={!running}
          snapToGrid={snapToGrid}
          snapGrid={nodeSnapGrid}
          nodesConnectable={!running}
          edgesReconnectable={!running}
          selectionKeyCode={null}
          selectionOnDrag={!running}
          selectionMode={SelectionMode.Partial}
          multiSelectionKeyCode="Shift"
          panOnDrag={[1, 2]}
          deleteKeyCode={null}
          fitView
          fitViewOptions={{ maxZoom: 0.9, padding: 0.2 }}
          minZoom={minCanvasZoom}
          maxZoom={maxCanvasZoom}
        >
          <Background gap={snapToGrid ? nodeSnapSpacing * 3 : 22} size={1} color="var(--grid)" />
          <MiniMap pannable zoomable ariaLabel="Workflow minimap" nodeColor={(node) => {
            const status = liveView.nodeStates.get(node.id)?.status;
            return status === 'completed' ? 'var(--success)' : status === 'failed' ? 'var(--destructive)' :
              status === 'waiting' ? 'var(--canvas-warning)' : status === 'running' ? 'var(--running)' : 'var(--border)';
          }} maskColor="color-mix(in srgb, var(--bg) 75%, transparent)" />
        </ReactFlow>
        <div className="workflow-status-legend" role="group" aria-label="Execution status colors">
          <span><i className="status-dot queued" aria-hidden="true" /> Waiting</span>
          <span><i className="status-dot running" aria-hidden="true" /> Running</span>
          <span><i className="status-dot completed" aria-hidden="true" /> Completed</span>
          <span><i className="status-dot failed" aria-hidden="true" /> Failed</span>
        </div>
        {!showPalette && !(compact && running) && (
          <Button ref={paletteToggle} type="button" variant="outline" size="sm"
            className="canvas-component-toggle"
            aria-label="Show component library"
            aria-expanded={false}
            onClick={togglePalette}>
            <Boxes size={15} /> Components
          </Button>
        )}
        {!nodes.length && (
          <div className="empty-canvas">
            <div className="empty-icon">
              <Boxes size={32} />
            </div>
            <h2>Build your workflow</h2>
            <p>Connect your workflow steps to a Start node.</p>
            {workspace.data?.path && (
              <small className="resolved-file-path">
                Workspace
                <code title={workspace.data.path}>{workspace.data.path}</code>
              </small>
            )}
            <Button
              type="button"
              disabled={running || !catalog.some(component => component.type === 'start')}
              onClick={() => {
                const start = catalog.find(component => component.type === 'start');
                if (start) add(start, position());
              }}
            >
              <Plus size={15} /> Add Start node
            </Button>
          </div>
        )}
        {selectedEdge && (
          <div className="canvas-edge-controls" role="group" aria-label="Selected connection">
            {selectedConnection && selectedConnection.condition !== 'branch_true' && selectedConnection.condition !== 'branch_false' && (
              <div className="edge-condition-editor">
                <label>
                  <span>Run target when</span>
                  <NativeSelect
                    aria-label="Connection condition"
                    disabled={running}
                    value={selectedConnection.condition ?? 'always'}
                    onChange={(event) => edit((d) => {
                      const connection = d.graph.connections.find((item) =>
                        `${item.sourceNodeId}:${item.targetNodeId}` === selectedEdge)!;
                      connection.condition = event.target.value as typeof connection.condition;
                    })}
                  >
                    <NativeSelectOption value="always">Source completes</NativeSelectOption>
                    <NativeSelectOption value="has_records">Output has rows</NativeSelectOption>
                    <NativeSelectOption value="no_records">Output has no rows</NativeSelectOption>
                    <NativeSelectOption value="field_equals">Any row column equals</NativeSelectOption>
                    <NativeSelectOption value="field_not_equals">No row column equals</NativeSelectOption>
                  </NativeSelect>
                </label>
                {['field_equals', 'field_not_equals'].includes(selectedConnection.condition ?? '') && (
                  <>
                    <Input
                      aria-label="Condition column"
                      placeholder="Column"
                      disabled={running}
                      value={selectedConnection.field ?? ''}
                      onChange={(event) => edit((d) => {
                        d.graph.connections.find((item) => `${item.sourceNodeId}:${item.targetNodeId}` === selectedEdge)!.field = event.target.value;
                      })}
                    />
                    <Input
                      aria-label="Condition value"
                      placeholder="Value"
                      disabled={running}
                      value={selectedConnection.value ?? ''}
                      onChange={(event) => edit((d) => {
                        d.graph.connections.find((item) => `${item.sourceNodeId}:${item.targetNodeId}` === selectedEdge)!.value = event.target.value;
                      })}
                    />
                  </>
                )}
              </div>
            )}
            <Button
              type="button"
              disabled={running}
              variant="destructive"
              size="sm"
              onClick={() => {
                edit((d) => {
                  d.graph.connections = d.graph.connections.filter(
                    (e) => `${e.sourceNodeId}:${e.targetNodeId}` !== selectedEdge,
                  );
                });
                setSelectedEdge(null);
              }}
            >
              Remove connection
            </Button>
          </div>
        )}
        <div className="canvas-footer">
          <span className="canvas-gesture-hint">Scroll to zoom. Right-drag to pan.</span>
          <Badge variant="outline" className="canvas-label">
            {nodes.length} {nodes.length === 1 ? 'node' : 'nodes'}
            {' · '}
            {document.graph.connections.length} {document.graph.connections.length === 1 ? 'connection' : 'connections'}
          </Badge>
        </div>
      </div>
      {selectedDefinition && (
        <>
          <div
            className="inspector-resizer"
            role="separator"
            aria-label="Resize node settings panel"
            aria-orientation="vertical"
            aria-valuemin={260}
            aria-valuemax={640}
            aria-valuenow={inspectorWidth}
            tabIndex={0}
            onMouseDown={startInspectorResize}
            onKeyDown={event => {
              if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
              event.preventDefault();
              setInspectorWidth(width => Math.min(640, Math.max(260, width + (event.key === 'ArrowLeft' ? 10 : -10))));
            }}
          />
          <Inspector
            definition={selectedDefinition}
            fiddlerStreams={selectedDefinition.editorKind === 'json_fiddler' ? fiddlerInputStreams(document, selected!, catalog, run) : undefined}
            disabled={running && (!selectedRetry || saving || retryNode.isPending)}
            running={running}
            configuring={selectedRetry?.configuring}
            retryError={retryNode.variables?.nodeId === selected ? retryNode.error?.message : undefined}
            failure={run?.events.filter(event => event.nodeId === selected && event.status === 'failed').at(-1)?.message}
            onRetrySaved={selectedRetry && !selectedRetry.configuring ? () => retryNode.mutate({ nodeId: selected!, retrySaved: true }) : undefined}
            onRetry={selectedRetry ? () => retryNode.mutate({ nodeId: selected! }) : undefined}
            onRun={() => onRun(selected!)}
            onSaveConnector={onSaveConnector}
            openConnectorSettings={settingsNodeId === selected}
            onConnectorSettingsOpenChange={(open) => {
              if (!open) setSettingsNodeId(null);
            }}
            width={inspectorWidth}
          />
        </>
      )}
      </div>
    </div>
  );
}
