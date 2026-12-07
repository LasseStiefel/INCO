import { Checkbox } from '@/components/ui/checkbox';
import { Button } from '@/components/ui/button';
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { Input } from '@/components/ui/input';
import { SettingsSection } from './NodeSettings';
import { FiddlerMergeSettings } from './FiddlerMergeSettings';
import { useState } from 'react';
import { ArrowDown, ArrowDownAZ, ArrowUp, ChevronDown, Columns3, CopyX, Filter, ListFilter, ListOrdered, Pencil, Plus, Rows3, Trash2 } from './icons';
import { useWorkspace } from './store';
import type {
  Component,
  JsonFiddlerOperation,
  JsonFiddlerOperationType,
  JsonFiddlerSettings,
} from './types';

const operationLabels: Record<JsonFiddlerOperationType, string> = {
  filter: 'Keep matching rows',
  delete_records: 'Remove matching rows',
  remove_rows_range: 'Remove row range',
  remove_columns: 'Remove columns',
  remove_columns_range: 'Remove column range',
  remove_empty_columns: 'Remove empty columns',
  rename_field: 'Rename column',
  set_value: 'Fill column',
  sort: 'Sort rows',
  limit: 'Keep first rows',
  distinct: 'Remove duplicate rows',
};

const operationDescriptions: Record<JsonFiddlerOperationType, string> = {
  filter: 'Keep rows that match a condition',
  delete_records: 'Discard rows that match a condition',
  remove_rows_range: 'Remove rows by their current position',
  remove_columns: 'Remove columns from every row',
  remove_columns_range: 'Remove columns by their current position',
  remove_empty_columns: 'Remove columns that contain only empty values',
  rename_field: 'Change a column name',
  set_value: 'Fill or replace values in a column',
  sort: 'Order rows by a column',
  limit: 'Keep a set number of rows',
  distinct: 'Keep unique rows or values',
};
const operationGroups = [
  { label: 'Rows', types: ['filter', 'delete_records', 'remove_rows_range', 'sort', 'limit', 'distinct'] },
  { label: 'Columns & values', types: ['remove_columns_range', 'remove_columns', 'remove_empty_columns', 'rename_field', 'set_value'] },
] as const;

function OperationIcon({ type }: { type: JsonFiddlerOperationType }) {
  const icons = { filter: Filter, delete_records: ListFilter, remove_rows_range: Rows3,
    remove_columns: Columns3, remove_columns_range: Columns3, remove_empty_columns: Columns3, rename_field: Pencil, set_value: Pencil,
    sort: ArrowDownAZ, limit: ListOrdered, distinct: CopyX };
  const Icon = icons[type];
  return <Icon size={16} aria-hidden="true" />;
}

function OperationPicker({ value, disabled, onSelect }: {
  value?: JsonFiddlerOperationType; disabled: boolean; onSelect: (type: JsonFiddlerOperationType) => void;
}) {
  const [open, setOpen] = useState(false);
  return <div className={`fiddler-picker ${open ? 'open' : ''}`} onKeyDown={event => {
    if (event.key === 'Escape') { setOpen(false); event.stopPropagation(); }
  }}>
    <Button variant="outline" size="sm" type="button" className="fiddler-picker-trigger" disabled={disabled}
      aria-expanded={open && !disabled} onClick={() => setOpen(!open)}>
      {value ? <><OperationIcon type={value} /><span>{operationLabels[value]}</span></> : <><Plus size={16} /><span>Add operation</span></>}
      <ChevronDown size={15} className={open ? 'rotated' : ''} />
    </Button>
    {open && !disabled && <div className="fiddler-picker-menu" aria-label="Choose data operation">
      {operationGroups.map(group => <div key={group.label}>
        <strong>{group.label}</strong>
        <div className="fiddler-picker-grid">{group.types.map(type => <Button variant="outline" size="sm"
          key={type} type="button" className={value === type ? 'active' : ''}
          onClick={() => { onSelect(type); setOpen(false); }}>
          <OperationIcon type={type} />
          <span><b>{operationLabels[type]}</b><small>{operationDescriptions[type]}</small></span>
        </Button>)}</div>
      </div>)}
    </div>}
  </div>;
}

const comparisons = [
  ['equals', 'Equals'],
  ['not_equals', 'Does not equal'],
  ['contains', 'Contains'],
  ['not_contains', 'Does not contain'],
  ['starts_with', 'Starts with'],
  ['ends_with', 'Ends with'],
  ['is_empty', 'Is empty'],
  ['is_not_empty', 'Is not empty'],
  ['greater_than', 'Greater than'],
  ['less_than', 'Less than'],
];

const blankOperation = (type: JsonFiddlerOperationType): JsonFiddlerOperation => ({
  id: crypto.randomUUID(),
  type,
  field: '',
  fields: [],
  target_field: '',
  operator: 'equals',
  value: '',
  value_type: 'string',
  descending: false,
  count: 100,
  range_start: 1,
  range_end: 1,
});

function normalize(component: Component): JsonFiddlerSettings {
  const settings = component.settings as Partial<JsonFiddlerSettings>;
  return {
    ...component.settings,
    input_paths: Array.isArray(settings.input_paths) ? settings.input_paths.filter(path => path.startsWith('node:')) : [],
    append_columns: Array.isArray(settings.append_columns) ? settings.append_columns : [],
    merge_mode: settings.merge_mode ?? 'append',
    join_left_key: settings.join_left_key ?? '',
    join_right_key: settings.join_right_key ?? '',
    join_type: settings.join_type ?? 'left',
    operations: Array.isArray(settings.operations)
      ? settings.operations.map((operation) => ({
          ...blankOperation(operation.type),
          ...operation,
          fields: Array.isArray(operation.fields) ? operation.fields : [],
        }))
      : [],
  } as JsonFiddlerSettings;
}

export function JsonFiddlerEditor({
  component,
  disabled,
  streams,
}: {
  component: Component;
  disabled: boolean;
  streams: { id: string; name: string; columns: string[] }[];
}) {
  const edit = useWorkspace((state) => state.edit);
  const settings = normalize(component);
  const sourceColumns = [...new Set(streams.flatMap(stream => stream.columns))];
  const update = (change: (settings: JsonFiddlerSettings) => void) =>
    edit((document) => {
      const target = document.components.find((item) => item.id === component.id)!;
      const current = normalize(target);
      change(current);
      target.settings = current;
    });

  const updateOperation = (id: string, change: Partial<JsonFiddlerOperation>) =>
    update((current) => {
      const operation = current.operations.find((item) => item.id === id);
      if (operation) Object.assign(operation, change);
    });

  return (
    <div className="fiddler-editor">
      <SettingsSection title="Incoming records">
        {streams.length === 0 ? (
          <p className="text-muted-foreground">Connect a data-producing node before running. You can configure transformation steps now.</p>
        ) : streams.length === 1 ? (
          <p className="text-muted-foreground">Records from {streams[0].name} flow into these transformation steps.</p>
        ) : (
          <FiddlerMergeSettings streams={streams} settings={settings} disabled={disabled} update={update} />
        )}
      </SettingsSection>
      <SettingsSection title="Transformation steps"><div className="fiddler-steps-heading"><div><strong>Run from top to bottom</strong><span>{settings.operations.length} {settings.operations.length === 1 ? 'step' : 'steps'}</span></div>
        <small>Apply in order · row and column positions start at 1</small></div>
      {settings.operations.map((operation, index) => (
        <div className="fiddler-operation" key={operation.id}>
          <div className="fiddler-operation-head">
            <span>{index + 1}</span>
            <OperationPicker value={operation.type} disabled={disabled}
              onSelect={type => updateOperation(operation.id, { type })} />
            <Button variant="ghost" size="icon-sm"
              type="button"
              className="icon-button"
              aria-label={`Move operation ${index + 1} up`}
              disabled={disabled || index === 0}
              onClick={() =>
                update((current) => {
                  [current.operations[index - 1], current.operations[index]] = [
                    current.operations[index],
                    current.operations[index - 1],
                  ];
                })
              }
            >
              <ArrowUp size={13} />
            </Button>
            <Button variant="ghost" size="icon-sm"
              type="button"
              className="icon-button"
              aria-label={`Move operation ${index + 1} down`}
              disabled={disabled || index === settings.operations.length - 1}
              onClick={() =>
                update((current) => {
                  [current.operations[index], current.operations[index + 1]] = [
                    current.operations[index + 1],
                    current.operations[index],
                  ];
                })
              }
            >
              <ArrowDown size={13} />
            </Button>
            <Button variant="outline" size="sm"
              type="button"
              className="icon-button danger"
              aria-label={`Delete operation ${index + 1}`}
              disabled={disabled}
              onClick={() => update((current) => current.operations.splice(index, 1))}
            >
              <Trash2 size={13} />
            </Button>
          </div>
          <OperationFields
            operation={operation}
            columns={sourceColumns}
            disabled={disabled}
            update={(change) => updateOperation(operation.id, change)}
          />
        </div>
      ))}
      <div className="fiddler-add-row">
        <OperationPicker disabled={disabled} onSelect={type => update((current) => current.operations.push(blankOperation(type)))} />
      </div></SettingsSection>
    </div>
  );
}

function OperationFields({
  operation,
  columns,
  disabled,
  update,
}: {
  operation: JsonFiddlerOperation;
  columns: string[];
  disabled: boolean;
  update: (change: Partial<JsonFiddlerOperation>) => void;
}) {
  const removeColumns = operation.type === 'remove_columns';
  const rangeOperation = operation.type === 'remove_rows_range' || operation.type === 'remove_columns_range';
  const needsField = operation.type !== 'limit' && operation.type !== 'remove_empty_columns' && !removeColumns && !rangeOperation;
  const comparison = operation.type === 'filter' || operation.type === 'delete_records';
  return (
    <div className="fiddler-fields">
      {needsField && (
        <label className="field">
          <span>{operation.type === 'distinct' ? 'Column (blank = entire row)' : 'Column'}</span>
          <Input
            list={`fiddler-columns-${operation.id}`}
            value={operation.field}
            disabled={disabled}
            placeholder="ProductCode"
            onChange={(event) => update({ field: event.target.value })}
          />
          <datalist id={`fiddler-columns-${operation.id}`}>
            {columns.map((column) => <option key={column} value={column} />)}
          </datalist>
        </label>
      )}
      {rangeOperation && <div className="fiddler-range-fields">
        <label className="field"><span>{operation.type === 'remove_rows_range' ? 'First row' : 'First column'}</span>
          <Input type="number" min="1" value={operation.range_start} disabled={disabled} onChange={event => update({ range_start: Math.max(1, Number(event.target.value)) })} />
        </label>
        <label className="field"><span>{operation.type === 'remove_rows_range' ? 'Last row' : 'Last column'}</span>
          <Input type="number" min={operation.range_start} value={operation.range_end} disabled={disabled} onChange={event => update({ range_end: Math.max(operation.range_start, Number(event.target.value)) })} />
        </label>
        <small>{operation.type === 'remove_rows_range' ? 'Example: 1 to 6 removes the first six current rows.' : `Example: 2 to 2 removes the second column${columns[1] ? ` (${columns[1]})` : ''} from every row.`}</small>
      </div>}
      {comparison && (
        <>
          <label className="field">
            <span>Condition</span>
            <NativeSelect
              value={operation.operator}
              disabled={disabled}
              onChange={(event) => update({ operator: event.target.value })}
            >
              {comparisons.map(([value, label]) => (
                <NativeSelectOption key={value} value={value}>
                  {label}
                </NativeSelectOption>
              ))}
            </NativeSelect>
          </label>
          {!['is_empty', 'is_not_empty'].includes(operation.operator) && (
            <label className="field">
              <span>Value</span>
              <Input
                value={operation.value}
                disabled={disabled}
                onChange={(event) => update({ value: event.target.value })}
              />
            </label>
          )}
        </>
      )}
      {removeColumns && (
        <label className="field">
          <span>Columns to remove</span>
          <Input
            value={operation.field || operation.fields.join(', ')}
            disabled={disabled}
            placeholder="ProductCode, Quantity"
            onChange={event => update({ field: event.target.value, fields: [] })}
          />
          <small>Enter comma-separated column names.</small>
        </label>
      )}
      {operation.type === 'rename_field' && (
        <label className="field">
          <span>New column name</span>
          <Input
            value={operation.target_field}
            disabled={disabled}
            onChange={(event) => update({ target_field: event.target.value })}
          />
        </label>
      )}
      {operation.type === 'set_value' && (
        <>
          <label className="field">
            <span>Value type</span>
            <NativeSelect
              value={operation.value_type}
              disabled={disabled}
              onChange={(event) =>
                update({ value_type: event.target.value as JsonFiddlerOperation['value_type'] })
              }
            >
              <NativeSelectOption value="string">Text</NativeSelectOption>
              <NativeSelectOption value="number">Number</NativeSelectOption>
              <NativeSelectOption value="boolean">True / false</NativeSelectOption>
              <NativeSelectOption value="null">Null</NativeSelectOption>
            </NativeSelect>
          </label>
          {operation.value_type !== 'null' && (
            <label className="field">
              <span>Value</span>
              {operation.value_type === 'boolean' ? (
                <NativeSelect
                  value={operation.value}
                  disabled={disabled}
                  onChange={(event) => update({ value: event.target.value })}
                >
                  <NativeSelectOption value="">Choose…</NativeSelectOption>
                  <NativeSelectOption value="true">True</NativeSelectOption>
                  <NativeSelectOption value="false">False</NativeSelectOption>
                </NativeSelect>
              ) : (
                <Input
                  type={operation.value_type === 'number' ? 'number' : 'text'}
                  value={operation.value}
                  disabled={disabled}
                  onChange={(event) => update({ value: event.target.value })}
                />
              )}
            </label>
          )}
        </>
      )}
      {operation.type === 'sort' && (
        <label className="check-row fiddler-check">
          <Checkbox
            checked={operation.descending}
            disabled={disabled}
            onCheckedChange={checked => update({ descending: checked === true })}
          />
          Descending
        </label>
      )}
      {operation.type === 'limit' && (
        <label className="field">
          <span>Maximum rows</span>
          <Input
            type="number"
            min="0"
            value={operation.count}
            disabled={disabled}
            onChange={(event) => update({ count: Number(event.target.value) })}
          />
        </label>
      )}
    </div>
  );
}
