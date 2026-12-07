import { useId } from 'react';
import { Button } from '@/components/ui/button';
import { Checkbox } from '@/components/ui/checkbox';
import { Input } from '@/components/ui/input';
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { Textarea } from '@/components/ui/textarea';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table';
import { CheckCircle2 } from './icons';
import {
  nameOfColumn,
  scalarTypes,
  typeLabels,
  type ColumnPreview,
  type PipelinePreview,
  type SemanticRule,
  type StagePreview,
  type StructureSettings,
  type ValidationSettings,
} from './connectorPipeline';

const valueText = (value: unknown) => (value === undefined ? '—' : JSON.stringify(value));

function Choice({
  label,
  checked,
  onChange,
  disabled,
}: {
  label: string;
  checked: boolean;
  disabled: boolean;
  onChange: (value: boolean) => void;
}) {
  return (
    <label className="check-row">
      <Checkbox
        checked={checked}
        disabled={disabled}
        onCheckedChange={(value) => onChange(value === true)}
      />
      {label}
    </label>
  );
}

function JsonPane({ title, text }: { title: string; text?: string | null }) {
  return (
    <section className="connector-preview-pane">
      <h3>{title}</h3>
      <pre tabIndex={0} aria-label={title}>
        {text || 'No preview available.'}
      </pre>
    </section>
  );
}

function SampleTable({ sample, label }: { sample?: StagePreview | null; label: string }) {
  if (!sample) return null;
  const rows = sample.rows.filter(
    (row): row is Record<string, unknown> =>
      !!row && typeof row === 'object' && !Array.isArray(row),
  );
  if (!rows.length)
    return <p className="text-muted-foreground text-sm">The preview table is empty.</p>;
  return (
    <div className="connector-grid-table">
      <Table aria-label={label}>
        <TableHeader>
          <TableRow>
            {sample.columns.map((column) => (
              <TableHead scope="col" key={column.name}>
                {nameOfColumn(column.name)}
              </TableHead>
            ))}
          </TableRow>
        </TableHeader>
        <TableBody>
          {rows.map((row, i) => (
            <TableRow key={i}>
              {sample.columns.map((column) => (
                <TableCell
                  key={column.name}
                  className={column.nested ? 'connector-warning-cell' : ''}
                >
                  {valueText(Object.hasOwn(row, column.name) ? row[column.name] : undefined)}
                </TableCell>
              ))}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </div>
  );
}

function Warnings({ stage }: { stage?: StagePreview | null }) {
  if (!stage?.warningCount) return null;
  return (
    <details className="connector-warning">
      <summary>
        {stage.warningCount} conversion {stage.warningCount === 1 ? 'warning' : 'warnings'}
      </summary>
      <ul className="connector-warning-list">
        {stage.warnings.map((message, index) => (
          <li key={index}>{message}</li>
        ))}
      </ul>
    </details>
  );
}

function ScriptFields({
  language,
  script,
  change,
  disabled,
  structure = false,
}: {
  language: string;
  script: string;
  disabled: boolean;
  structure?: boolean;
  change: (patch: { language?: string; script?: string }) => void;
}) {
  const instructions =
    language === 'python'
      ? structure
        ? 'Define convert(data) and return an array of row objects.'
        : 'Define convert(value) and return the converted value.'
      : structure
        ? 'Write C# statements using data. Return a JSON row array.'
        : 'Write C# statements using value. Return the converted value.';
  const placeholder =
    language === 'python'
      ? structure
        ? 'def convert(data):\n    return data'
        : 'def convert(value):\n    return float(value) * 0.45359237'
      : structure
        ? 'return data;'
        : 'return (value?.GetValue<double>() ?? 0) * 0.45359237;';
  return (
    <>
      <label className="field">
        <span>{structure ? 'Custom conversion' : 'Conversion function'}</span>
        <NativeSelect
          value={language}
          disabled={disabled}
          onChange={(event) => change({ language: event.target.value })}
        >
          <NativeSelectOption value="">
            {structure ? 'Use the data path' : 'None'}
          </NativeSelectOption>
          <NativeSelectOption value="python">Python</NativeSelectOption>
          <NativeSelectOption value="csharp">C#</NativeSelectOption>
        </NativeSelect>
      </label>
      {language && (
        <label className="field">
          <span>{structure ? 'Structure script' : 'Column function'}</span>
          <small>{instructions}</small>
          <Textarea
            className="connector-code"
            rows={6}
            disabled={disabled}
            value={script}
            placeholder={placeholder}
            onChange={(event) => change({ script: event.target.value })}
            spellCheck={false}
          />
        </label>
      )}
    </>
  );
}

export function StandardPanel({
  settings,
  preview,
  disabled,
  change,
}: {
  settings: StructureSettings;
  preview?: PipelinePreview;
  disabled: boolean;
  change: (patch: Partial<StructureSettings>) => void;
}) {
  const pathId = useId();
  const names = [
    ...new Set([
      ...(preview?.standard?.columns.map((column) => column.name) ?? []),
      ...settings.dropColumns,
    ]),
  ];
  const status = preview?.structureStatus;
  const valid = status === 'Matches the table format';
  return (
    <>
      <div className="connector-setting-grid">
        <label className="field">
          <span>Data model</span>
          <NativeSelect
            value={settings.model}
            disabled={disabled}
            onChange={(event) => change({ model: event.target.value })}
          >
            <NativeSelectOption value="table">Table</NativeSelectOption>
          </NativeSelect>
        </label>
        {!settings.language && (
          <label className="field">
            <span>Data path</span>
            <Input
              type="text"
              value={settings.path}
              disabled={disabled}
              list={pathId}
              placeholder="Top-level rows"
              onChange={(event) => change({ path: event.target.value })}
            />
            <datalist id={pathId}>
              {preview?.paths.filter(Boolean).map((path) => (
                <option key={path} value={path} />
              ))}
            </datalist>
          </label>
        )}
      </div>
      <details className="connector-options">
        <summary>Structure options</summary>
        <div className="connector-option-content">
          <Choice
            label="Fill missing cells with null"
            checked={settings.fillMissing}
            onChange={(fillMissing) => change({ fillMissing })}
            disabled={disabled}
          />
          <Choice
            label="Remove columns containing only nulls"
            checked={settings.dropAllNull}
            onChange={(dropAllNull) => change({ dropAllNull })}
            disabled={disabled}
          />
          <Choice
            label="Keep unused data in a raw preview"
            checked={settings.keepRaw}
            onChange={(keepRaw) => change({ keepRaw })}
            disabled={disabled}
          />
          {names.length > 0 && (
            <fieldset className="connector-column-list">
              <legend>Columns to remove</legend>
              {names.map((name) => (
                <Choice
                  key={name}
                  label={nameOfColumn(name)}
                  checked={settings.dropColumns.includes(name)}
                  disabled={disabled}
                  onChange={(checked) =>
                    change({
                      dropColumns: checked
                        ? [...settings.dropColumns, name]
                        : settings.dropColumns.filter((column) => column !== name),
                    })
                  }
                />
              ))}
            </fieldset>
          )}
          <ScriptFields
            language={settings.language}
            script={settings.script}
            change={change}
            disabled={disabled}
            structure
          />
        </div>
      </details>
      {status && (
        <div className={valid ? 'connector-valid-status' : 'connector-warning'} role="status">
          {valid && <CheckCircle2 size={20} aria-hidden="true" />}
          <span>{status}</span>
        </div>
      )}
      <div className="connector-preview-grid">
        <JsonPane title="Incoming JSON" text={preview?.incoming} />
        <section className="connector-preview-pane">
          <h3>
            Outgoing table
            {preview?.standard && (
              <span>
                {preview.standard.rowCount} {preview.standard.rowCount === 1 ? 'row' : 'rows'}
              </span>
            )}
          </h3>
          {preview?.standard ? (
            <SampleTable sample={preview.standard} label="Standard table preview" />
          ) : (
            <p>No table preview available.</p>
          )}
          {preview?.standard?.columns.some((column) => column.nested) && (
            <p className="connector-warning-text">
              Convert highlighted objects and arrays to scalar values before validation.
            </p>
          )}
        </section>
      </div>
      {settings.keepRaw && preview?.raw && <JsonPane title="Raw remainder" text={preview.raw} />}
    </>
  );
}

function TypeSelect({
  label,
  value,
  disabled,
  onChange,
  original,
  choices = scalarTypes,
}: {
  label: string;
  value: string;
  disabled: boolean;
  onChange: (value: string) => void;
  original?: string;
  choices?: string[];
}) {
  return (
    <NativeSelect
      aria-label={label}
      value={value}
      disabled={disabled}
      onChange={(event) => onChange(event.target.value)}
    >
      <NativeSelectOption value="">
        {original ? (typeLabels[original] ?? original) : 'Keep current type'}
      </NativeSelectOption>
      {choices
        .filter((type) => type !== original)
        .map((type) => (
          <NativeSelectOption key={type} value={type}>
            {typeLabels[type]}
          </NativeSelectOption>
        ))}
    </NativeSelect>
  );
}

export function DataTypesPanel({
  settings,
  preview,
  disabled,
  change,
}: {
  settings: Record<string, string>;
  preview?: PipelinePreview;
  disabled: boolean;
  change: (value: Record<string, string>) => void;
}) {
  const incoming = preview?.standard?.columns ?? [];
  const outgoing = new Map(preview?.types?.columns.map((column) => [column.name, column]));
  return (
    <>
      {incoming.length ? (
        <div className="connector-grid-table">
          <Table aria-label="Column type conversions">
            <TableHeader>
              <TableRow>
                {[
                  'Column',
                  'Incoming type',
                  'Incoming example',
                  'Outgoing type',
                  'Outgoing example',
                ].map((label) => (
                  <TableHead key={label} scope="col">
                    {label}
                  </TableHead>
                ))}
              </TableRow>
            </TableHeader>
            <TableBody>
              {incoming.map((column) => (
                <TableRow key={column.name}>
                  <TableCell>{nameOfColumn(column.name)}</TableCell>
                  <TableCell className={column.nested ? 'connector-warning-cell' : ''}>
                    {typeLabels[column.type]}
                    {column.nested && ' · Convert in Semantics'}
                  </TableCell>
                  <TableCell>{valueText(column.example)}</TableCell>
                  <TableCell>
                    <TypeSelect
                      label={`Outgoing type for ${nameOfColumn(column.name)}`}
                      value={settings[column.name] ?? ''}
                      disabled={disabled || column.nested}
                      original={column.type}
                      choices={column.nested ? [] : scalarTypes}
                      onChange={(value) => {
                        const next = { ...settings, [column.name]: value };
                        if (!value) delete next[column.name];
                        change(next);
                      }}
                    />
                  </TableCell>
                  <TableCell>{valueText(outgoing.get(column.name)?.example)}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </div>
      ) : (
        <p>No columns are available in the table preview.</p>
      )}
      <Warnings stage={preview?.types} />
    </>
  );
}

export function SemanticsPanel({
  settings,
  preview,
  disabled,
  change,
}: {
  settings: SemanticRule[];
  preview?: PipelinePreview;
  disabled: boolean;
  change: (value: SemanticRule[]) => void;
}) {
  const inputColumns = preview?.types?.columns ?? [];
  const update = (index: number, patch: Partial<SemanticRule>) =>
    change(settings.map((rule, i) => (i === index ? { ...rule, ...patch } : rule)));
  return (
    <>
      {settings.map((rule, index) => {
        const columns = [
          ...new Set([
            ...inputColumns.map((column) => column.name),
            ...settings.slice(0, index).map((prior) => prior.output),
            rule.column,
          ]),
        ];
        return (
          <fieldset className="connector-rule" key={index}>
            <legend>Column rule {index + 1}</legend>
            <div className="connector-setting-grid">
              <label className="field">
                <span>Source column</span>
                <NativeSelect
                  value={rule.column}
                  disabled={disabled}
                  onChange={(event) => update(index, { column: event.target.value })}
                >
                  {columns.map((name) => (
                    <NativeSelectOption key={name} value={name}>
                      {nameOfColumn(name)}
                    </NativeSelectOption>
                  ))}
                </NativeSelect>
              </label>
              <label className="field">
                <span>Output column name</span>
                <Input
                  value={rule.output}
                  disabled={disabled}
                  onChange={(event) => update(index, { output: event.target.value })}
                />
              </label>
            </div>
            <Choice
              label="Keep the source column"
              checked={rule.keepSource}
              onChange={(keepSource) => update(index, { keepSource })}
              disabled={disabled}
            />
            <ScriptFields
              language={rule.language}
              script={rule.script}
              change={(patch) => update(index, patch)}
              disabled={disabled}
            />
            <label className="field">
              <span>Result type</span>
              <TypeSelect
                label={`Result type for rule ${index + 1}`}
                value={rule.type}
                disabled={disabled}
                onChange={(type) => update(index, { type })}
              />
            </label>
            {!disabled && (
              <Button
                variant="outline"
                type="button"
                onClick={() => change(settings.filter((_, i) => i !== index))}
              >
                Remove rule
              </Button>
            )}
          </fieldset>
        );
      })}
      {!disabled && (
        <Button
          variant="outline"
          type="button"
          disabled={!inputColumns.length}
          onClick={() => {
            const column = inputColumns[0].name;
            change([
              ...settings,
              { column, output: column, keepSource: false, language: '', script: '', type: '' },
            ]);
          }}
        >
          Add column rule
        </Button>
      )}
      {!settings.length && disabled && <p>No semantic rules are configured.</p>}
      <SampleTable sample={preview?.semantics} label="Semantics table preview" />
      <Warnings stage={preview?.semantics} />
    </>
  );
}

export function ValidationPanel({
  settings,
  preview,
  disabled,
  change,
}: {
  settings: ValidationSettings;
  preview?: PipelinePreview;
  disabled: boolean;
  change: (value: ValidationSettings) => void;
}) {
  const byName = new Map<string, ColumnPreview>(
    preview?.semantics?.columns.map((column) => [column.name, column]),
  );
  return (
    <>
      {preview?.valid && (
        <div className="connector-valid-status" role="status">
          <CheckCircle2 size={20} aria-hidden="true" /> Sample passes validation
        </div>
      )}
      {preview?.validationError && (
        <p className="connector-error" role="alert">
          {preview.validationError}
        </p>
      )}
      {settings.columns.length > 0 && (
        <div className="connector-grid-table">
          <Table aria-label="Required schema columns">
            <TableHeader>
              <TableRow>
                <TableHead scope="col">Required column</TableHead>
                <TableHead scope="col">Type</TableHead>
                <TableHead scope="col">Allow null</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {settings.columns.map((column, index) => (
                <TableRow key={column.name}>
                  <TableCell>{nameOfColumn(column.name)}</TableCell>
                  <TableCell>
                    {!disabled && byName.get(column.name)?.type === 'null' ? (
                      <NativeSelect
                        value={column.type}
                        aria-label={`Schema type for ${nameOfColumn(column.name)}`}
                        onChange={(event) =>
                          change({
                            ...settings,
                            columns: settings.columns.map((item, i) =>
                              i === index ? { ...item, type: event.target.value } : item,
                            ),
                          })
                        }
                      >
                        {scalarTypes.map((type) => (
                          <NativeSelectOption key={type} value={type}>
                            {typeLabels[type]}
                          </NativeSelectOption>
                        ))}
                      </NativeSelect>
                    ) : (
                      (typeLabels[column.type] ?? column.type)
                    )}
                  </TableCell>
                  <TableCell>
                    <Checkbox
                      aria-label={`Allow null in ${nameOfColumn(column.name)}`}
                      checked={column.nullable}
                      disabled={disabled}
                      onCheckedChange={(checked) =>
                        change({
                          ...settings,
                          columns: settings.columns.map((item, i) =>
                            i === index ? { ...item, nullable: checked === true } : item,
                          ),
                        })
                      }
                    />
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </div>
      )}
      <div className="connector-setting-grid">
        <label className="field">
          <span>Minimum rows (optional)</span>
          <Input
            type="number"
            min={0}
            step={1}
            placeholder="Any number"
            value={settings.minimumRows ?? ''}
            disabled={disabled}
            onChange={(event) =>
              change({
                ...settings,
                minimumRows: event.target.value === '' ? null : Number(event.target.value),
              })
            }
          />
        </label>
        <Choice
          label="Block entire workflow on error"
          checked={settings.blockWorkflow}
          onChange={(blockWorkflow) => change({ ...settings, blockWorkflow })}
          disabled={disabled}
        />
      </div>
      <details className="connector-options">
        <summary>Advanced JSON Schema</summary>
        <div className="connector-option-content">
          <label className="field">
            <span>JSON Schema</span>
            <Textarea
              rows={14}
              className="connector-code"
              spellCheck={false}
              disabled={disabled}
              value={settings.advancedSchema ?? preview?.generatedSchema ?? ''}
              placeholder="Preview the sample to generate a starter schema."
              onChange={(event) => change({ ...settings, advancedSchema: event.target.value })}
            />
          </label>
          {!disabled && settings.advancedSchema != null && (
            <Button
              variant="outline"
              type="button"
              onClick={() => change({ ...settings, advancedSchema: null })}
            >
              Use generated schema
            </Button>
          )}
          <p className="text-muted-foreground text-sm">
            The table format and required columns apply alongside this schema.
          </p>
        </div>
      </details>
    </>
  );
}
