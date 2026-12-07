import { Checkbox } from '@/components/ui/checkbox';
import { Button } from '@/components/ui/button';
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { Input } from '@/components/ui/input';
import { useId, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Plus, Trash2, ShieldCheck } from './icons';
import { api } from './api';
import { useWorkspace } from './store';
import type { Component, DataContent } from './types';

export interface GateCondition {
  id: string; mode: 'cell' | 'column' | 'row' | 'table' | 'row_count' | 'file_exists';
  left_path: string; left_column: string; left_row: number;
  operator: string; right_source: 'literal' | 'data';
  right_path: string; right_column: string; right_row: number;
  value: string; value_type: 'text' | 'number' | 'boolean' | 'null';
  match: 'all' | 'any' | 'none'; case_sensitive: boolean; ignore_row_order: boolean;
}
type GateSettings = { combine: 'all' | 'any'; conditions: GateCondition[] };
type Evaluation = { open: boolean; conditions: { number: number; passed: boolean; message: string }[] };
const blankCondition = (): GateCondition => ({ id: crypto.randomUUID(), mode: 'cell', left_path: '', left_column: '', left_row: 1,
  operator: 'equals', right_source: 'literal', right_path: '', right_column: '', right_row: 1, value: '', value_type: 'text',
  match: 'all', case_sensitive: true, ignore_row_order: false });
const operators = [
  ['equals', 'Equals'], ['not_equals', 'Does not equal'], ['greater_than', 'Greater than'], ['greater_or_equal', 'Greater than or equal'],
  ['less_than', 'Less than'], ['less_or_equal', 'Less than or equal'], ['contains', 'Contains'], ['not_contains', 'Does not contain'],
  ['starts_with', 'Starts with'], ['ends_with', 'Ends with'], ['is_empty', 'Is empty or null'], ['is_not_empty', 'Is not empty or null'],
];
const numericOperators = ['equals', 'not_equals', 'greater_than', 'greater_or_equal', 'less_than', 'less_or_equal'];

function DataOperand({ side, condition, disabled, onChange }: {
  side: 'left' | 'right'; condition: GateCondition; disabled: boolean; onChange: (value: Partial<GateCondition>) => void;
}) {
  const id = useId();
  const path = condition[`${side}_path`];
  const files = useQuery({ queryKey: ['table-files'], queryFn: () => api<string[]>('/data/table-files') });
  const preview = useQuery({ queryKey: ['gate-columns', path], enabled: Boolean(path) && !path.startsWith('node:'), retry: false,
    queryFn: () => api<DataContent>(`/data/content?name=${encodeURIComponent(path)}&limit=25`) });
  const columns = Object.keys(preview.data?.table?.[0] ?? {});
  const label = side === 'left' ? 'Left' : 'Right';
  return <div className="gate-operand">
    <label className="field"><span>{label} input</span>
      <NativeSelect value={path} disabled={disabled} onChange={e => onChange({ [`${side}_path`]: e.target.value })}>
        <NativeSelectOption value="">Automatic (incoming workflow data)</NativeSelectOption>
        {(files.data ?? []).map(file => <NativeSelectOption key={file} value={file}>{file}</NativeSelectOption>)}
      </NativeSelect>
    </label>
    {(condition.mode === 'cell' || condition.mode === 'column') && <label className="field"><span>{label} column</span>
      <Input list={`${id}-columns`} value={condition[`${side}_column`]} disabled={disabled} placeholder="Quantity"
        onChange={e => onChange({ [`${side}_column`]: e.target.value })} />
      <datalist id={`${id}-columns`}>{columns.map(column => <option key={column} value={column} />)}</datalist>
    </label>}
    {(condition.mode === 'cell' || condition.mode === 'row') && <label className="field"><span>{label} row (starts at 1)</span>
      <Input type="number" min={1} step={1} value={condition[`${side}_row`]} disabled={disabled}
        onChange={e => onChange({ [`${side}_row`]: Number(e.target.value) })} />
    </label>}
    {preview.data?.missing && <small>File not found. Leave the input blank to use the incoming table.</small>}
    {preview.error && <small>Column suggestions unavailable. You can enter a column name.</small>}
  </div>;
}

export function GateEditor({ component, disabled }: { component: Component; disabled: boolean }) {
  const edit = useWorkspace(s => s.edit);
  const settings: GateSettings = {
    combine: component.settings.combine === 'any' ? 'any' : 'all',
    conditions: Array.isArray(component.settings.conditions) ? component.settings.conditions as GateCondition[] : [],
  };
  const [result, setResult] = useState<{ settings: string; evaluation?: Evaluation; error?: string }>();
  const [checking, setChecking] = useState(false);
  const signature = JSON.stringify(component.settings);
  const update = (change: (draft: GateSettings) => void) => edit(document => {
    const target = document.components.find(c => c.id === component.id)!;
    const draft = structuredClone(settings); change(draft);
    target.settings = { ...target.settings, ...draft };
  });
  const updateCondition = (index: number, value: Partial<GateCondition>) => update(draft => Object.assign(draft.conditions[index], value));
  return <div className="gate-editor">
    <label className="field"><span>Open gate when</span>
      <NativeSelect value={settings.combine} disabled={disabled} onChange={e => update(d => { d.combine = e.target.value as GateSettings['combine']; })}>
        <NativeSelectOption value="all">All conditions pass (AND)</NativeSelectOption><NativeSelectOption value="any">Any condition passes (OR)</NativeSelectOption>
      </NativeSelect>
    </label>
    {settings.conditions.map((condition, index) => {
      const structural = condition.mode === 'row' || condition.mode === 'table';
      const unary = condition.operator === 'is_empty' || condition.operator === 'is_not_empty';
      const available = structural || condition.value_type === 'boolean' || condition.value_type === 'null'
        ? operators.filter(([key]) => ['equals', 'not_equals', ...(!structural ? ['is_empty', 'is_not_empty'] : [])].includes(key))
        : condition.mode === 'row_count' ? operators.filter(([key]) => numericOperators.includes(key))
        : condition.value_type === 'number' ? operators.filter(([key]) => numericOperators.includes(key) || key.startsWith('is_'))
        : operators.filter(([key]) => !numericOperators.slice(2).includes(key));
      return <fieldset className="gate-condition" key={condition.id} disabled={disabled}>
        <legend>Condition {index + 1}</legend>
        <Button variant="ghost" size="icon-sm" type="button" className="gate-remove icon-button" aria-label={`Remove condition ${index + 1}`}
          onClick={() => update(d => { d.conditions.splice(index, 1); })}><Trash2 size={14} /></Button>
        <label className="field"><span>Compare</span>
          <NativeSelect value={condition.mode} onChange={e => {
            const mode = e.target.value as GateCondition['mode'];
            updateCondition(index, { mode, operator: 'equals', right_source: mode === 'row' || mode === 'table' ? 'data' : condition.right_source,
              value_type: mode === 'row_count' ? 'number' : condition.value_type });
          }}>
            {component.type === 'branch' && <NativeSelectOption value="file_exists">File exists</NativeSelectOption>}
            <NativeSelectOption value="cell">A cell value</NativeSelectOption><NativeSelectOption value="column">Values in a column</NativeSelectOption><NativeSelectOption value="row">A complete row</NativeSelectOption>
            <NativeSelectOption value="table">Complete tables</NativeSelectOption><NativeSelectOption value="row_count">Number of rows</NativeSelectOption>
          </NativeSelect>
        </label>
        {condition.mode === 'file_exists' ? <label className="field"><span>File path</span>
          <Input value={condition.value} placeholder="orders.csv" onChange={event => updateCondition(index, { value: event.target.value })} />
          <small>Use an absolute path or a path relative to the project folder.</small>
        </label> : <>
        <DataOperand side="left" condition={condition} disabled={disabled} onChange={value => updateCondition(index, value)} />
        {!structural && condition.mode !== 'row_count' && <label className="field"><span>Compare values as</span>
          <NativeSelect value={condition.value_type} onChange={e => updateCondition(index, { value_type: e.target.value as GateCondition['value_type'], operator: 'equals', right_source: e.target.value === 'null' ? 'literal' : condition.right_source })}>
            <NativeSelectOption value="text">Text</NativeSelectOption><NativeSelectOption value="number">Number</NativeSelectOption><NativeSelectOption value="boolean">True / false</NativeSelectOption><NativeSelectOption value="null">Null</NativeSelectOption>
          </NativeSelect>
        </label>}
        <label className="field"><span>Condition</span><NativeSelect value={condition.operator} onChange={e => updateCondition(index, { operator: e.target.value })}>
          {available.map(([value, label]) => <NativeSelectOption value={value} key={value}>{label}</NativeSelectOption>)}
        </NativeSelect></label>
        {!unary && <>
          {!structural && condition.value_type !== 'null' && <label className="field"><span>Compare with</span>
            <NativeSelect value={condition.right_source} onChange={e => updateCondition(index, { right_source: e.target.value as GateCondition['right_source'] })}>
              <NativeSelectOption value="literal">A fixed value</NativeSelectOption><NativeSelectOption value="data">Another {condition.mode === 'column' ? 'column' : condition.mode === 'row_count' ? 'table’s row count' : 'cell'}</NativeSelectOption>
            </NativeSelect>
          </label>}
          {condition.right_source === 'data' ? <DataOperand side="right" condition={condition} disabled={disabled} onChange={value => updateCondition(index, value)} />
            : condition.value_type !== 'null' && <label className="field"><span>Expected value</span>
              {condition.value_type === 'boolean' ? <NativeSelect value={condition.value || ''} onChange={e => updateCondition(index, { value: e.target.value })}>
                <NativeSelectOption value="" disabled>Select true or false</NativeSelectOption><NativeSelectOption value="true">True</NativeSelectOption><NativeSelectOption value="false">False</NativeSelectOption>
              </NativeSelect> : <Input type={condition.value_type === 'number' ? 'number' : 'text'} step="any" value={condition.value}
                onChange={e => updateCondition(index, { value: e.target.value })} />}
            </label>}
        </>}
        {condition.mode === 'column' && <>
          <label className="field"><span>Rows that must match</span><NativeSelect value={condition.match} onChange={e => updateCondition(index, { match: e.target.value as GateCondition['match'] })}>
            <NativeSelectOption value="all">All rows</NativeSelectOption><NativeSelectOption value="any">At least one row</NativeSelectOption><NativeSelectOption value="none">No rows</NativeSelectOption>
          </NativeSelect></label>
          <small>{condition.right_source === 'data' && !unary ? 'Columns are paired by row position and must have the same row count. ' : ''}An empty column does not pass.</small>
        </>}
        {(structural || condition.value_type === 'text') && <label className="check-row"><Checkbox disabled={disabled} checked={condition.case_sensitive}
          onCheckedChange={checked => updateCondition(index, { case_sensitive: checked === true })} />Case-sensitive text</label>}
        {condition.mode === 'table' && <label className="check-row"><Checkbox disabled={disabled} checked={condition.ignore_row_order}
          onCheckedChange={checked => updateCondition(index, { ignore_row_order: checked === true })} />Ignore row order (keep duplicate counts)</label>}
        {structural && <small>All columns and value types must match. Column order does not matter.</small>}
        </>}
      </fieldset>;
    })}
    <Button variant="outline" size="sm" type="button" disabled={disabled || settings.conditions.length >= 100} onClick={() => update(d => { d.conditions.push(blankCondition()); })}>
      <Plus size={14} /> Add condition
    </Button>
    {!settings.conditions.length && <p className="schema-error">Add at least one condition.</p>}
    {component.type !== 'branch' && <div className="gate-preview">
      <Button variant="outline" size="sm" type="button" disabled={disabled || checking || settings.conditions.some(c => !c.left_path || c.left_path.startsWith('node:') || (c.right_source === 'data' && (!c.right_path || c.right_path.startsWith('node:'))))} onClick={async () => {
        setChecking(true);
        try { setResult({ settings: signature, evaluation: await api<Evaluation>('/gate/evaluate', 'POST', component.settings) }); }
        catch (error) { setResult({ settings: signature, error: (error as Error).message }); }
        finally { setChecking(false); }
      }}><ShieldCheck size={14} /> {checking ? 'Checking…' : 'Check now'}</Button>
      <p>Check now previews explicit files only. Run the connected flow to evaluate in-memory inputs.</p>
      {result && result.settings !== signature && <small>Conditions changed. Check again for a current result.</small>}
      {result?.settings === signature && <div role="status">
        {result.error ? <p className="schema-error">{result.error}</p> : result.evaluation && <>
          <strong className={`gate-verdict ${result.evaluation.open ? 'open' : 'closed'}`}>{result.evaluation.open ? 'Open — flow can continue' : 'Closed — branch will be skipped'}</strong>
          <ul>{result.evaluation.conditions.map(item => <li key={item.number}>Condition {item.number}: {item.passed ? 'Pass' : 'No match'} — {item.message}</li>)}</ul>
        </>}
      </div>}
    </div>}
  </div>;
}
