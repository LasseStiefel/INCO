import { Alert, AlertDescription } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { RadioGroup, RadioGroupItem } from '@/components/ui/radio-group';
import { Checkbox } from '@/components/ui/checkbox';
import { Button } from '@/components/ui/button';
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { Textarea } from '@/components/ui/textarea';
import { Input } from '@/components/ui/input';
import { SettingsSection } from './NodeSettings';
import { useEffect, useMemo, useState } from 'react';
import { CheckCircle2, ChevronDown, FileJson, Plus, ShieldCheck, Trash2 } from './icons';
import { api } from './api';
import type { Component } from './types';
import { useWorkspace } from './store';

type Column = { name: string; type: string; required: boolean; nullable?: boolean };
type Mode = 'none' | 'automatic' | 'table' | 'custom';
const types = ['string', 'integer', 'number', 'boolean'];
const modes: { value: Mode; label: string; detail: string }[] = [
  { value: 'none', label: 'No schema', detail: 'Pass the table through' },
  { value: 'automatic', label: 'Automatic', detail: 'Infer, then confirm' },
  { value: 'table', label: 'Table', detail: 'Choose columns' },
  { value: 'custom', label: 'Custom', detail: 'Write JSON Schema' },
];

function SchemaPreview({ text, title }: { text: string; title: string }) {
  const parsed = useMemo(() => {
    try {
      const value = JSON.parse(text) as { properties?: Record<string, unknown>; required?: string[] };
      if (!value || typeof value !== 'object' || Array.isArray(value)) return null;
      return value;
    } catch { return null; }
  }, [text]);
  const properties = parsed?.properties && typeof parsed.properties === 'object' ? Object.keys(parsed.properties) : [];
  return <div className="schema-preview">
    <div className="schema-preview-head"><FileJson size={16} /><div><strong>{title}</strong><small>{parsed ? `${properties.length} columns · ${parsed.required?.length ?? 0} required` : 'JSON needs checking'}</small></div></div>
    {properties.length > 0 && <div className="schema-preview-columns">{properties.slice(0, 8).map(name => <Badge key={name} variant="secondary">{name}</Badge>)}{properties.length > 8 && <Badge variant="outline">+{properties.length - 8} more</Badge>}</div>}
    <details><summary>View complete JSON Schema <ChevronDown size={13} /></summary><pre>{text}</pre></details>
  </div>;
}

export function DataCheckerEditor({ component, disabled }: { component: Component; disabled: boolean }) {
  const edit = useWorkspace(state => state.edit);
  const [files, setFiles] = useState<string[]>([]);
  const [sample, setSample] = useState('');
  const [candidate, setCandidate] = useState('');
  const [reviewing, setReviewing] = useState(false);
  const [error, setError] = useState('');
  const configuredMode = String(component.settings.input_schema_mode ?? 'automatic');
  const mode = (configuredMode in { none: 1, automatic: 1, table: 1, custom: 1 } ? configuredMode : 'automatic') as Mode;
  const columns = Array.isArray(component.settings.input_schema_columns) ? component.settings.input_schema_columns as Column[] : [];
  const storedSchema = component.settings.input_schema_json;
  const schemaText = typeof storedSchema === 'string' ? storedSchema : storedSchema ? JSON.stringify(storedSchema, null, 2) : '';
  const confirmed = Boolean(component.settings.input_schema_confirmed);
  const tableSchema = useMemo(() => {
    const selected = columns.filter(column => column.name.trim());
    if (!selected.length) return '';
    const properties = Object.fromEntries(selected.map(column => [column.name.trim(), { type: column.nullable ? [column.type, 'null'] : column.type }]));
    const required = selected.filter(column => column.required).map(column => column.name.trim());
    return JSON.stringify({ $schema: 'https://json-schema.org/draft/2020-12/schema', type: 'object', properties,
      ...(required.length ? { required } : {}), additionalProperties: false }, null, 2);
  }, [columns]);

  useEffect(() => { api<string[]>('/data/table-files').then(setFiles).catch(() => setFiles([])); }, []);
  useEffect(() => { if (mode === 'automatic' && schemaText && !confirmed) setCandidate(schemaText); }, [component.id, confirmed, mode, schemaText]);
  const update = (key: string, value: unknown) => edit(document => {
    document.components.find(item => item.id === component.id)!.settings[key] = value;
  });
  const updateColumn = (index: number, values: Partial<Column>) =>
    update('input_schema_columns', columns.map((column, i) => i === index ? { ...column, ...values } : column));
  const infer = async () => {
    setError(''); setCandidate('');
    try {
      if (!sample) throw new Error('Choose a table JSON file to use as the sample.');
      const result = await api<{ schema: string }>('/data-checker/schema/infer', 'POST', { name: sample });
      setCandidate(result.schema);
      setReviewing(true);
    } catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not infer a schema.'); }
  };
  const confirm = () => {
    try {
      const parsed: unknown = JSON.parse(candidate);
      if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) throw new Error();
      edit(document => {
        const settings = document.components.find(item => item.id === component.id)!.settings;
        settings.input_schema_json = candidate;
        settings.input_schema_confirmed = true;
      });
      setReviewing(false); setError('');
    } catch { setError('The proposed schema must be a JSON object.'); }
  };

  return <SettingsSection title="Incoming record schema"><div className="input-schema-editor">
    <div className="schema-heading"><div className="schema-heading-title"><ShieldCheck size={17} /><strong>Data check</strong></div>
      <span>Validate the incoming table before passing it on.</span></div>
    <RadioGroup className="schema-mode-grid grid-cols-2" aria-label="Data check schema mode" value={mode} disabled={disabled}
      onValueChange={value => { update('input_schema_mode', value); setReviewing(false); setError(''); }}>
      {modes.map(option => <label key={option.value} className={`schema-mode-card ${mode === option.value ? 'active' : ''}`}>
        <RadioGroupItem value={option.value} />
        <span><strong>{option.label}</strong><small>{option.detail}</small></span>
      </label>)}
    </RadioGroup>

    {mode === 'automatic' && <div className="schema-mode-panel">
      {schemaText && <SchemaPreview text={schemaText} title={confirmed ? 'Saved and enforced schema' : 'Saved proposal awaiting confirmation'} />}
      {confirmed && !reviewing && <div className="schema-confirmed"><CheckCircle2 size={15} /> Schema confirmed</div>}
      <p className="schema-note">Generate from a sample file or run the block once to use the incoming table.</p>
      <label className="field"><span>Sample table file</span><NativeSelect disabled={disabled} value={sample} onChange={event => setSample(event.target.value)}>
        <NativeSelectOption value="">Choose a file…</NativeSelectOption>{files.map(file => <NativeSelectOption key={file} value={file}>{file}</NativeSelectOption>)}
      </NativeSelect></label>
      <div className="schema-actions"><Button variant="outline" size="sm" type="button" disabled={disabled || !sample} onClick={infer}>Generate proposal</Button>
        {confirmed && !reviewing && <Button variant="outline" size="sm" type="button" disabled={disabled} onClick={() => { setCandidate(schemaText); setReviewing(true); }}>Edit saved schema</Button>}</div>
      {(!confirmed || reviewing) && candidate && <div className="schema-review">
        <label className="field"><span>Review proposed schema</span><Textarea rows={10} disabled={disabled} value={candidate} onChange={event => setCandidate(event.target.value)} spellCheck={false} /></label>
        <Button variant="default" size="sm" type="button" className="primary" disabled={disabled} onClick={confirm}>Confirm and use schema</Button>
      </div>}
    </div>}

    {mode === 'table' && <div className="schema-mode-panel">
      <p className="schema-note">Define the columns in each incoming record. Unknown columns are rejected.</p>
      {columns.map((column, index) => <div className="schema-column" key={index}>
        <div className="schema-column-head"><strong>Column {index + 1}</strong><Button variant="outline" size="sm" type="button" aria-label={`Remove column ${index + 1}`} disabled={disabled}
          onClick={() => update('input_schema_columns', columns.filter((_, i) => i !== index))}><Trash2 size={14} /></Button></div>
        <div className="schema-column-fields"><label><span>Name</span><Input placeholder="Column name" disabled={disabled} value={column.name}
          onChange={event => updateColumn(index, { name: event.target.value })} /></label>
          <label><span>Type</span><NativeSelect disabled={disabled} value={column.type}
            onChange={event => updateColumn(index, { type: event.target.value })}>{types.map(type => <NativeSelectOption key={type}>{type}</NativeSelectOption>)}</NativeSelect></label></div>
        <div className="schema-column-flags"><label><Checkbox disabled={disabled} checked={column.required}
          onCheckedChange={checked => updateColumn(index, { required: checked === true })} /> Required</label>
          <label><Checkbox disabled={disabled} checked={Boolean(column.nullable)}
            onCheckedChange={checked => updateColumn(index, { nullable: checked === true })} /> Allow null</label></div>
      </div>)}
      <Button variant="outline" size="sm" type="button" className="schema-add" disabled={disabled} onClick={() => update('input_schema_columns', [...columns, { name: '', type: 'string', required: false, nullable: false }])}><Plus size={14} /> Add column</Button>
      {tableSchema && <SchemaPreview text={tableSchema} title="Schema generated from table" />}
    </div>}

    {mode === 'custom' && <div className="schema-mode-panel">
      {schemaText && <SchemaPreview text={schemaText} title="Schema saved on this checker" />}
      <p className="schema-note">Write a JSON Schema for one table row.</p>
      <label className="field"><span>JSON Schema</span><Textarea rows={12} disabled={disabled} value={schemaText} spellCheck={false}
        onChange={event => update('input_schema_json', event.target.value)} placeholder={'{\n  "type": "object",\n  "properties": {}\n}'} /></label>
      <Button variant="outline" size="sm" type="button" disabled={disabled} onClick={() => {
        try { const parsed: unknown = JSON.parse(schemaText); if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) throw new Error(); setError(''); }
        catch { setError('The schema must be a valid JSON object.'); }
      }}>Check JSON syntax</Button>
    </div>}
    {error && <Alert variant="destructive"><AlertDescription>{error}</AlertDescription></Alert>}
  </div></SettingsSection>;
}
