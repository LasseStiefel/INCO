import type { ConnectorPipeline } from './connectorPipeline';

export interface Field {
  key: string;
  label: string;
  kind: 'Text' | 'Multiline' | 'Integer' | 'Boolean' | 'File' | 'Password';
  required: boolean;
  placeholder: string;
}
export interface Definition {
  type: string;
  displayName: string;
  category?: 'connector' | 'system' | 'tool' | 'advanced';
  helpText: string;
  editorKind: string;
  defaultOutputPath: string;
  acceptsData?: boolean;
  producesData?: boolean;
  fields: Field[];
  actions: { key: string; label: string; defaultEnabled: boolean; dataBehavior?: string }[];
  defaults: Record<string, unknown>;
}
export interface Component {
  id: string;
  name: string;
  type: string;
  enabled: boolean;
  lastUpdate: string;
  settings: Record<string, unknown>;
  pipeline?: ConnectorPipeline | null;
}
export interface GraphNode {
  id: string;
  connectorId: string;
  x: number;
  y: number;
  actions: { action: string; enabled: boolean; outputPath: string; outputMode?: 'auto' | 'overwrite' | 'create' }[];
}
export interface Workflow {
  version: number;
  revision: number;
  name: string;
  components: Component[];
  graph: {
    version: number;
    nodes: GraphNode[];
    connections: {
      sourceNodeId: string;
      targetNodeId: string;
      condition?: 'always' | 'has_records' | 'no_records' | 'field_equals' | 'field_not_equals' | 'branch_true' | 'branch_false';
      field?: string;
      value?: string;
    }[];
  };
}
export interface Diagnostic {
  message: string;
  nodeId?: string;
  field?: string;
}
export interface RunEvent {
  sequence: number;
  runId: string;
  nodeId?: string;
  action?: string;
  status: string;
  message: string;
  timestamp: string;
  sourceNodeId?: string;
  targetNodeId?: string;
  gateOpen?: boolean;
  data?: { behavior: string; rowCount: number; sources: string[]; preview: string; previewTruncated: boolean };
}
export interface Run {
  nodeRetries?: { id: string; nodeId: string; configuring?: boolean }[];
  nodeData?: Record<string, NonNullable<RunEvent['data']>>;
  triggerNodeId?: string;
  recurring?: boolean;
  breakpoints?: { id: string; name: string }[];
  plannedNodeIds?: string[];
  id: string;
  revision: number;
  status: string;
  startedAt: string;
  finishedAt?: string;
  events: RunEvent[];
}
export interface Artifact {
  name: string;
  length: number;
  modified: string;
}
export interface DataContent {
  name: string;
  missing: boolean;
  total: number;
  table: Record<string, unknown>[] | null;
  raw: string;
  modified?: string;
  modifiedTicks?: string;
}
export type JsonFiddlerOperationType =
  | 'filter'
  | 'delete_records'
  | 'remove_rows_range'
  | 'remove_columns'
  | 'remove_columns_range'
  | 'remove_empty_columns'
  | 'rename_field'
  | 'set_value'
  | 'sort'
  | 'limit'
  | 'distinct';

export interface JsonFiddlerOperation {
  id: string;
  type: JsonFiddlerOperationType;
  field: string;
  fields: string[];
  target_field: string;
  operator: string;
  value: string;
  value_type: 'string' | 'number' | 'boolean' | 'null';
  descending: boolean;
  count: number;
  range_start: number;
  range_end: number;
}

export interface JsonFiddlerSettings extends Record<string, unknown> {
  input_paths: string[];
  operations: JsonFiddlerOperation[];
  merge_mode: 'append' | 'join' | 'select';
  join_left_key: string;
  join_right_key: string;
  join_type: 'left' | 'inner' | 'full';
  append_columns: { id: string; source_id: string; input_column: string; output_column: string }[];
}
export type StartSchedule = Record<string, string>;
