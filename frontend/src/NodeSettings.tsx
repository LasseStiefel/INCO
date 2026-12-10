import type { ReactNode } from 'react';
import type { Component, Definition, Field, GraphNode } from './types';

export function SettingsSection({ title, description, children }: { title: string; description?: string; children: ReactNode }) {
  return <fieldset className="settings-section"><legend>{title}</legend>
    {description && <p className="settings-section-help">{description}</p>}{children}</fieldset>;
}

const groups: Record<string, [string, string[]][]> = {
  start: [['Schedule', ['recurring', 'interval_minutes', 'disable_recurring_on_error']]],
  excel: [['Workbook', ['file_path', 'sheet_name']], ['Read options', ['header_row', 'remove_empty_columns']]],
  adx: [['Connection', ['cluster_url', 'database_name']], ['Query', ['query']]],
  sql: [['Query', ['query']]],
  python: [['Script', ['script', 'required_system_variables']]], typescript: [['Script', ['script']]],
  debug: [['Run output', ['message']], ['Pause', ['pause_seconds']]],
  run_external_program: [['Program', ['program_path', 'argument_file_path']], ['Response', ['response_file_path']]],
  create_pdf: [['Document', ['title']]],
  data_checker: [['On validation failure', ['error_message']]],
};
export function fieldGroups(type: string, fields: Field[]) {
  const configured = groups[type] ?? [];
  const assigned = new Set(configured.flatMap(([, keys]) => keys));
  const runtime = fields.filter(f => !assigned.has(f.key) && /timeout|maximum_rows/.test(f.key));
  const remaining = fields.filter(f => !assigned.has(f.key) && !runtime.includes(f));
  return [...configured.map(([title, keys]) => ({ title, fields: keys.flatMap(key => fields.filter(f => f.key === key)) })),
    { title: 'Options', fields: remaining }, { title: 'Execution limits', fields: runtime }].filter(group => group.fields.length);
}

const filename = (value: unknown) => String(value ?? '').split(/[\\/]/).pop() || '';
const count = (value: unknown) => Array.isArray(value) ? value.length : 0;
export function nodeSummary(component: Component, node: GraphNode, definition: Definition): [string, string] {
  const s = component.settings;
  const destination = node.actions.find(a => ['save_json', 'create_pdf'].includes(a.action));
  switch (component.type) {
    case 'start': return ['Schedule', s.recurring ? `Every ${s.interval_minutes ?? 10} minutes` : 'Manual start'];
    case 'excel': return ['Workbook', filename(s.file_path) || 'Choose a workbook'];
    case 'adx': return ['Database', String(s.database_name || 'Choose a database')];
    case 'sql': { const profiles = Array.isArray(s.profiles) ? s.profiles as {Id: string; Name: string}[] : []; return ['Connection', profiles.find(p => p.Id === s.profile_id)?.Name || 'Choose a connection']; }
    case 'api': return ['Request', `${String(s.mode || 'rest').toUpperCase()} · ${s.mode === 'soap' ? s.soap_operation || 'Choose an operation' : s.method || 'GET'}`];
    case 'python': case 'typescript': return ['Script', String(s.script ?? '').trim() ? `${String(s.script).trim().split('\n').length} lines` : 'Add a script'];
    case 'runpltsim': return ['Model', filename(s.model_path) || 'Choose a model'];
    case 'run_external_program': return ['Program', filename(s.program_path) || 'Choose a program'];
    case 'read_data': return ['Table file', filename(s.input_path) || 'Choose a table file'];
    case 'save_json': case 'create_pdf': return ['Destination', filename(destination?.outputPath) || 'Set an output path'];
    case 'branch':
    case 'gate': return ['Conditions', `${count(s.conditions)} · ${s.combine === 'any' ? 'Any must pass' : 'All must pass'}`];
    case 'json_fiddler': return ['Transform', `${count(s.operations)} steps · ${s.merge_mode === 'join' ? 'Join columns' : s.merge_mode === 'select' ? 'Select branch' : 'Append rows'}`];
    case 'data_checker': return ['Schema', ({none:'Pass through',automatic:s.input_schema_confirmed ? 'Automatic · confirmed' : 'Automatic · needs confirmation',table:`${count(s.input_schema_columns)} columns`,custom:'Custom JSON Schema'} as Record<string,string>)[String(s.input_schema_mode || 'automatic')] || 'Choose a schema'];
    case 'debug': return ['Inspect', node.actions.some(a => a.action === 'debug_breakpoint' && a.enabled) ? 'Manual breakpoint' : node.actions.some(a => a.action === 'debug_pause' && a.enabled) ? `Pause ${s.pause_seconds ?? 0} seconds` : 'Print to run output'];
    default: return ['Action', definition.actions[0]?.label || definition.displayName];
  }
}
