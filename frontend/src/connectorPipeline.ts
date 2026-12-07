export type EditConnectorSettings = (edit: (settings: Record<string, unknown>) => void) => void;

export type StructureSettings = {
  model: string;
  path: string;
  keepRaw: boolean;
  fillMissing: boolean;
  dropAllNull: boolean;
  dropColumns: string[];
  language: string;
  script: string;
};
export type SemanticRule = {
  column: string;
  output: string;
  keepSource: boolean;
  language: string;
  script: string;
  type: string;
};
export type SchemaColumn = { name: string; type: string; nullable: boolean };
export type ValidationSettings = {
  blockWorkflow: boolean;
  minimumRows: number | null;
  columns: SchemaColumn[];
  schema: string | null;
  advancedSchema: string | null;
};
export type ConnectorPipeline = {
  savedThrough: number;
  structure: StructureSettings;
  types: Record<string, string>;
  semantics: SemanticRule[];
  validation: ValidationSettings;
};
export type ColumnPreview = {
  name: string;
  type: string;
  example: unknown;
  nullable: boolean;
  nested: boolean;
  missing: boolean;
};
export type StagePreview = {
  rowCount: number;
  rows: unknown[];
  columns: ColumnPreview[];
  warnings: string[];
  warningCount: number;
};
export type PipelinePreview = {
  incoming: string | null;
  raw: string | null;
  paths: string[];
  standard: StagePreview | null;
  types: StagePreview | null;
  semantics: StagePreview | null;
  structureStatus: string | null;
  generatedSchema: string | null;
  validationError: string | null;
  valid: boolean;
  failedStage: number | null;
  stageError: string | null;
};
export type ConnectorSample = { source: string; capturedAt: string; count: number };
export type ConnectorPreviewInfo = {
  sample: ConnectorSample | null;
  latest: { capturedAt: string; preview: PipelinePreview } | null;
};

export const scalarTypes = ['string', 'integer', 'number', 'boolean'];
export const typeLabels: Record<string, string> = {
  string: 'Text',
  integer: 'Integer',
  number: 'Number',
  boolean: 'Boolean',
  mixed: 'Mixed types',
  null: 'Null',
  object: 'Object',
  array: 'Array',
};
export const supportedConnectors = [
  'api',
  'excel',
  'sql',
  'adx',
  'runpltsim',
  'run_external_program',
  'read_data',
];

export function newPipeline(): ConnectorPipeline {
  return {
    savedThrough: 0,
    structure: {
      model: 'table',
      path: '',
      keepRaw: false,
      fillMissing: false,
      dropAllNull: false,
      dropColumns: [],
      language: '',
      script: '',
    },
    types: {},
    semantics: [],
    validation: {
      blockWorkflow: true,
      minimumRows: null,
      columns: [],
      schema: null,
      advancedSchema: null,
    },
  };
}

export function nameOfColumn(name: string) {
  if (name.trim()) return name;
  if (/^\t[\t ]+$/.test(name)) {
    const position = Number.parseInt(name.slice(1).replaceAll('\t', '1').replaceAll(' ', '0'), 2);
    if (position) return `Unnamed column ${position}`;
  }
  return 'Unnamed column';
}
