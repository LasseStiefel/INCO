import { MissingVariableAction } from './VariableSetup';
import { Badge } from '@/components/ui/badge';
import { Checkbox } from '@/components/ui/checkbox';
import './connector-forms.css';
import { Button } from '@/components/ui/button';
import { Textarea } from '@/components/ui/textarea';
import { Input } from '@/components/ui/input';
import { SettingsSection, fieldGroups } from './NodeSettings';
import type { Component, Definition, Field } from './types';
import { useWorkspace } from './store';
import { pickFile, pickSaveFile } from './api';
import { FolderOpen, X } from './icons';
import { ComponentIcon } from './ComponentIcon';
import { JsonFiddlerEditor } from './JsonFiddlerEditor';
import { GateEditor } from './GateEditor';
import { SqlEditor } from './SqlEditor';
import { ApiEditor } from './ApiEditor';
import { DataCheckerEditor } from './DataCheckerEditor';
import { OutputDestination } from './OutputDestination';
import { ResolvedFilePath } from './ResolvedFilePath';
import { ReadDataEditor } from './ReadDataEditor';
import { PlantSimulationEditor } from './PlantSimulationEditor';
import { ExpandedNodeEditor } from './ExpandedNodeEditor';
import { ConnectorSettingsEditor } from './ConnectorSettingsEditor';
import { supportedConnectors, type EditConnectorSettings } from './connectorPipeline';
import { confirmComponentDeletion } from './ConfirmDialog';
import { lazy, Suspense, useState } from 'react';

const CodeEditor = lazy(() => import('./CodeEditor').then(module => ({ default: module.CodeEditor })));

const connectionOverview: Record<string, string[]> = {
  api: ['endpoint', 'method'],
  excel: ['file_path', 'sheet_name', 'header_row'],
  sql: ['profile_id', 'query'],
  adx: ['cluster_url', 'database_name', 'query'],
  runpltsim: ['model_path', 'pltsim_version', 'pltsim_license', 'pltsim_data_table_return'],
  run_external_program: ['program_path', 'argument_file_path', 'response_file_path'],
  read_data: ['input_path'],
};

function ConnectorOverview({ component, definition }: { component: Component; definition: Definition }) {
  const profiles = component.settings.profiles as { Id: string; Name: string }[] | undefined;
  return (
    <section className="connector-overview" aria-label="Connection configuration">
      <h3>Connection</h3>
      <dl>
        {(connectionOverview[component.type] ?? []).map(key => {
          const field = definition.fields.find(item => item.key === key);
          const label = key === 'profile_id' ? 'Connection profile' : key === 'input_path' ? 'Source file' : field?.label;
          const value = key === 'profile_id'
            ? profiles?.find(profile => profile.Id === component.settings.profile_id)?.Name
            : component.settings[key];
          const display = typeof value === 'string' || typeof value === 'number' ? String(value).trim() : '';
          return <div key={key}>
            <dt>{label}</dt>
            <dd title={display || undefined}>{display || <span className="muted">Not set</span>}</dd>
          </div>;
        })}
      </dl>
    </section>
  );
}

export function FieldInput({
  field,
  component,
  disabled,
  editSettings,
}: {
  field: Field;
  component: Component;
  disabled?: boolean;
  editSettings?: EditConnectorSettings;
}) {
  const edit = useWorkspace((s) => s.edit);
  const value = component.settings[field.key];
  const update = (value: unknown) => {
    if (editSettings) editSettings(settings => { settings[field.key] = value; });
    else edit(d => { d.components.find(c => c.id === component.id)!.settings[field.key] = value; });
  };
  if (field.key === 'required_system_variables') {
    const names = [...new Set(String(value ?? '').split(/[,\s]+/).filter(Boolean))];
    return <div className="secret-variable-field">
      <label className="field"><span>{field.label}</span>
        <Input disabled={disabled} placeholder={field.placeholder} value={String(value ?? '')}
          onChange={event => update(event.target.value)} />
      </label>
      {names.map(name => <MissingVariableAction key={name} variable={name} disabled={disabled} />)}
    </div>;
  }
  if (field.key === 'script' && (component.type === 'python' || component.type === 'typescript'))
    return (
      <ExpandedNodeEditor title={`Edit ${field.label}`} nodeName={component.name}>
        <Suspense fallback={<Textarea aria-label={field.label} rows={22} value={String(value ?? '')} disabled={disabled} onChange={event => update(event.target.value)} />}>
          <CodeEditor value={String(value ?? '')} language={component.type} ariaLabel={field.label} disabled={disabled} onChange={update} />
        </Suspense>
      </ExpandedNodeEditor>
    );
  return (
    <label className={`field nodrag nowheel ${field.kind === 'Boolean' ? 'boolean-field' : ''} ${field.key === 'script' ? 'python-script-field' : field.key.endsWith('_simtalk') ? 'simtalk-script-field' : ''}`}>
      <span>
        {field.label}
        {field.required && <b className="required"> *</b>}
      </span>
      {field.kind === 'Boolean' ? (
        <Checkbox
          checked={Boolean(value)}
          disabled={disabled}
          onCheckedChange={checked => update(checked === true)}
        />
      ) : (
        <div className="input-row">
          {field.kind === 'Multiline' ? (
            <Textarea
              rows={field.key === 'script' ? 22 : field.key.endsWith('_simtalk') ? 12 : 4}
              value={String(value ?? '')}
              disabled={disabled}
              onChange={(e) => update(e.target.value)}
              placeholder={field.placeholder}
            />
          ) : (
            <Input
              type={field.kind === 'Integer' ? 'number' : field.kind === 'Password' ? 'password' : 'text'}
              value={String(value ?? '')}
              disabled={disabled}
              onChange={(e) =>
                update(field.kind === 'Integer' ? Number(e.target.value) : e.target.value)
              }
              placeholder={
                field.placeholder || (field.kind === 'File' ? 'Enter a local file path' : '')
              }
            />
          )}
          {field.kind === 'File' && window.chrome?.webview && (
            <Button variant="ghost" size="icon-sm"
              type="button"
              className="icon-button"
              disabled={disabled}
              title="Browse files"
              onClick={async () => {
                const path = await pickFile();
                if (path) update(path);
              }}
            >
              <FolderOpen size={15} />
            </Button>
          )}
        </div>
      )}
      {field.kind === 'File' && <ResolvedFilePath path={String(value ?? '')} />}
    </label>
  );
}

export function Inspector({
  definition,
  disabled,
  running,
  onRetry,
  onRetrySaved,
  failure,
  retryError,
  configuring,
  onRun,
  width,
  fiddlerStreams,
  onSaveConnector,
  openConnectorSettings,
  onConnectorSettingsOpenChange,
}: {
  definition: Definition;
  disabled: boolean;
  running: boolean;
  onRetry?: () => void;
  onRetrySaved?: () => void;
  failure?: string;
  retryError?: string;
  configuring?: boolean;
  onRun: () => void;
  width?: number;
  fiddlerStreams?: { id: string; name: string; columns: string[] }[];
  onSaveConnector: (component: Component) => Promise<void>;
  openConnectorSettings: boolean;
  onConnectorSettingsOpenChange: (open: boolean) => void;
}) {
  const { document, selected, edit, select, duplicate } = useWorkspace();
  const node = document!.graph.nodes.find((n) => n.id === selected);
  const component = document!.components.find((c) => c.id === node?.connectorId);
  const [workbook, setWorkbook] = useState<{ runNode: string; path: string } | null>(null);
  if (!component || !node) return null;
  const pipelineConnector = supportedConnectors.includes(component.type);
  const specialized = pipelineConnector || ['data_checker', 'gate', 'json_fiddler'].includes(definition.editorKind);
  const waitsForResponse = node.actions.some(action => action.action === 'wait_for_response' && action.enabled);
  const fields = definition.fields
    .filter(field => !(definition.editorKind === 'gate' && field.key === 'conditions'))
    .map(field => component.type === 'run_external_program' && field.key === 'response_file_path'
      ? { ...field, required: waitsForResponse } : field);
  const missingWorkbook = Boolean(onRetry && component.type === 'excel' && failure?.startsWith('Excel file not found'));
  const configuredWorkbook = String(component.settings.file_path ?? '').trim().replace(/\\/g, '/').replace(/^\.\//, '').toLowerCase();
  const failedWorkbook = failure?.slice('Excel file not found:'.length).trim().replace(/\\/g, '/').toLowerCase();
  const replacementChosen = (workbook?.runNode === node.id && workbook.path === component.settings.file_path) ||
    Boolean(missingWorkbook && configuredWorkbook && failedWorkbook &&
      !failedWorkbook.endsWith('/' + configuredWorkbook) && failedWorkbook !== configuredWorkbook);
  const chooseWorkbookFirst = missingWorkbook && Boolean(window.chrome?.webview) && !replacementChosen;
  const chooseWorkbook = async () => {
    const path = await pickFile();
    if (!path) return;
    edit(draft => {
      const target = draft.components.find(item => item.id === component.id);
      if (target) target.settings.file_path = path;
    });
    setWorkbook({ runNode: node.id, path });
  };
  return (
    <aside
      className={`inspector ${['json_fiddler', 'api', 'plant_simulation', 'gate', 'data_checker', 'sql'].includes(definition.editorKind) || ['python', 'typescript'].includes(component.type) ? 'wide-inspector' : ''}`}
      aria-label={`${definition.displayName} settings`}
      style={width ? { width } : undefined}
    >
      <div className="panel-heading">
        <span>Node settings</span>
        <Button variant="ghost" size="icon-sm"
          className="icon-button"
          title="Close inspector"
          aria-label="Close inspector"
          onClick={() => select(null)}
        >
          <X size={16} aria-hidden="true" />
        </Button>
      </div>
      <div className="inspector-body">
        <div className="inspector-identity">
          <div className="type-mark" aria-hidden="true"><ComponentIcon type={component.type} /></div>
          <div>
            <h2>{component.name}</h2>
            <Badge variant="secondary" className="inspector-node-type">{definition.category ?? 'connector'} · {definition.displayName}</Badge>
          </div>
        </div>
        {!onRetry && <p className="muted">{definition.helpText}</p>}
        {onRetry && failure && <div className="node-failure" role="alert">
          <strong>Waiting for retry</strong>
          <p title={failure}>{missingWorkbook ? `Excel file not found: ${failure.split(/[\\/]/).at(-1)?.trim()}` : failure}</p>
        </div>}
        {onRetry && <p className="muted">{configuring ? 'Use the latest run data to configure the connector. Save Validation to continue.' : 'Update the settings, then retry to save your changes and continue the run.'}</p>}
        <SettingsSection title="Node"><label className="field">
          <span>Name</span>
          <Input
            value={component.name}
            disabled={running}
            onChange={(e) =>
              edit((d) => {
                d.components.find((c) => c.id === component.id)!.name = e.target.value;
              })
            }
          />
        </label>
        <label className="check-row">
          <Checkbox
            checked={component.enabled}
            disabled={running}
            onCheckedChange={checked =>
              edit((d) => {
                d.components.find((c) => c.id === component.id)!.enabled = checked === true;
              })
            }
          />{' '}
          Enabled
        </label>
        </SettingsSection>
        {specialized && <div className="node-configuration">
        {definition.editorKind === 'data_checker' && <DataCheckerEditor key={component.id} component={component} disabled={disabled} />}
        {definition.editorKind === 'gate' && <SettingsSection title="Branch conditions"><GateEditor key={component.id} component={component} disabled={disabled} /></SettingsSection>}
        {pipelineConnector && <ConnectorSettingsEditor key={component.id} component={component} definition={definition} disabled={disabled} running={running} onSave={onSaveConnector}
          sidebar={<ConnectorOverview component={component} definition={definition} />}
          openOnMount={openConnectorSettings} onOpenChange={onConnectorSettingsOpenChange}
          connection={(draft, locked, editSettings, direction) => {
            if (definition.editorKind === 'api') return <ApiEditor component={draft} disabled={locked} editSettings={editSettings} />;
            if (definition.editorKind === 'plant_simulation') return <PlantSimulationEditor component={draft} definition={definition} disabled={locked} editSettings={editSettings} direction={direction} />;
            if (definition.editorKind === 'read_data') return <ReadDataEditor component={draft} disabled={locked} editSettings={editSettings} />;
            return <>
              {definition.editorKind === 'sql' && <SettingsSection title="Connection profile"><SqlEditor component={draft} disabled={locked} editSettings={editSettings} /></SettingsSection>}
              {fieldGroups(draft.type, fields).map(group => <SettingsSection key={group.title} title={group.title}>
                {group.fields.map(field => <FieldInput key={field.key} field={field} component={draft} disabled={locked} editSettings={editSettings} />)}
              </SettingsSection>)}
            </>;
          }} />}
        {definition.editorKind === 'json_fiddler' && <JsonFiddlerEditor key={component.id} component={component} disabled={disabled} streams={fiddlerStreams ?? []} />}
        </div>}
        {!pipelineConnector && definition.editorKind !== 'json_fiddler' && fieldGroups(component.type, fields).map(group => (
          <SettingsSection key={group.title} title={group.title} description={component.type === 'debug' && group.title === 'Pause' ? 'Used when the Pause branch action is enabled. A manual breakpoint waits for you to resume instead.' : undefined}>
            {group.fields.filter(field => component.type !== 'start' || field.key === 'recurring' || component.settings.recurring)
              .map(field => <FieldInput key={field.key} field={field} component={component} disabled={disabled} />)}
          </SettingsSection>
        ))}
        {(definition.actions.length > 1 || node.actions.some(a => ['save_json', 'create_pdf'].includes(a.action))) && <h3 className="settings-heading-label">{definition.actions.length > 1 ? 'Actions in execution order' : 'Output'}</h3>}
        {node.actions.map((action) => (definition.actions.length > 1 || ['save_json', 'create_pdf'].includes(action.action)) && (
          <div className="action-setting" key={action.action}>
            {definition.actions.length > 1 && <label className="check-row">
              <Checkbox
                checked={action.enabled}
                disabled={running}
                onCheckedChange={checked =>
                  edit((d) => {
                    d.graph.nodes
                      .find((n) => n.id === node.id)!
                      .actions.find((a) => a.action === action.action)!.enabled = checked === true;
                  })
                }
              />
              {definition.actions.find((a) => a.key === action.action)?.label ?? action.action}
            </label>}
            {action.action === 'save_json' && <OutputDestination
              mode={action.outputMode ?? 'auto'} path={action.outputPath} disabled={disabled}
              onChange={(mode, path) => edit(d => {
                const target = d.graph.nodes.find(n => n.id === node.id)!.actions.find(a => a.action === action.action)!;
                target.outputMode = mode;
                target.outputPath = path;
              })}
            />}
            {action.action === 'create_pdf' && <label className="field"><span>PDF file path</span>
              <div className="input-row">
                <Input value={action.outputPath} disabled={disabled} placeholder="Choose a PDF destination" onChange={event => edit(d => {
                  const target = d.graph.nodes.find(n => n.id === node.id)!.actions.find(a => a.action === action.action)!;
                  target.outputPath = event.target.value;
                })} />
                {window.chrome?.webview && <Button variant="ghost" size="icon-sm" type="button" className="icon-button" title="Browse for PDF destination" aria-label="Browse for PDF destination"
                  disabled={disabled} onClick={async () => {
                    const path = await pickSaveFile(action.outputPath.split(/[\\/]/).pop() || 'workflow_report.pdf');
                    if (path) edit(d => {
                      const target = d.graph.nodes.find(n => n.id === node.id)!.actions.find(a => a.action === action.action)!;
                      target.outputPath = path;
                    });
                  }}><FolderOpen size={15} /></Button>}
              </div>
              <ResolvedFilePath path={action.outputPath} kind="pdf" />
              <small>Creates or replaces this PDF at the selected location each time the workflow runs.</small>
            </label>}
          </div>
        ))}
      </div>
      <div className="inspector-footer">
        {onRetry && retryError && <p className="node-failure" role="alert">{retryError}</p>}
        <div className="button-row">
          {onRetry && !missingWorkbook && onRetrySaved && <Button variant="outline" type="button" disabled={disabled} onClick={onRetrySaved}>Retry</Button>}
          <Button variant="default" size="lg" disabled={onRetry ? disabled : running || !component.enabled}
            onClick={chooseWorkbookFirst ? chooseWorkbook : onRetry ?? onRun}>
            {chooseWorkbookFirst ? 'Choose workbook…' : onRetry
              ? (configuring ? 'Continue run' : replacementChosen ? 'Save and retry' : 'Save and retry node')
              : component.type === 'start' ? 'Start flow' : 'Test node'}
          </Button>
        </div>
        <div className="button-row">
          <Button variant="outline" size="sm" disabled={running} onClick={duplicate}>
            Duplicate node
          </Button>
          <Button variant="destructive" size="sm"
            disabled={running}
            onClick={confirmComponentDeletion}
          >
            Delete node
          </Button>
        </div>
      </div>
    </aside>
  );
}
