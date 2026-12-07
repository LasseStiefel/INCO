import {
  Bug,
  Braces,
  Database,
  FileInput,
  FileText,
  FileSpreadsheet,
  Globe,
  Play,
  Save,
  GitBranch,
  ShieldCheck,
  Terminal,
  Workflow,
} from './icons';

const icons = {
  start: Play,
  data_checker: ShieldCheck,
  gate: ShieldCheck,
  branch: GitBranch,
  debug: Bug,
  save_json: Save,
  create_pdf: FileText,
  read_data: FileInput,
  excel: FileSpreadsheet,
  sql: Database,
  api: Globe,
  adx: Database,
  json_fiddler: Braces,
  process: Terminal,
  python: Braces,
  typescript: Braces,
  runpltsim: Workflow,
} as const;

export function ComponentIcon({ type, size = 18 }: { type: string; size?: number }) {
  const Icon = icons[type as keyof typeof icons] ?? Workflow;
  return <Icon size={size} strokeWidth={1.8} aria-hidden="true" />;
}
