import { Input } from '@/components/ui/input';
import { SettingsSection } from './NodeSettings';
import type { Component, Definition } from './types';
import { FieldInput } from './Fields';
import { useWorkspace } from './store';
import { incomingSources } from './dataInputs';
import type { EditConnectorSettings } from './connectorPipeline';

export function PlantSimulationEditor({ component, definition, disabled, editSettings, direction }: {
  component: Component;
  definition: Definition;
  disabled: boolean;
  editSettings?: EditConnectorSettings;
  direction?: 'outgoing' | 'incoming';
}) {
  const document = useWorkspace(state => state.document);
  const edit = useWorkspace(state => state.edit);
  const sources = incomingSources(document, component.id);
  const configuredTables = component.settings.pltsim_input_tables as Record<string, string> | undefined;
  const field = (key: string) => {
    const item = definition.fields.find(candidate => candidate.key === key);
    return item ? <FieldInput key={key} field={item} component={component} disabled={disabled} editSettings={editSettings} /> : null;
  };
  const update: EditConnectorSettings = editSettings ?? (change => edit(d => {
    change(d.components.find(item => item.id === component.id)!.settings);
  }));
  const updateInput = (id: string, value: string) => update(settings => {
    const tables = { ...((settings.pltsim_input_tables as Record<string, string> | undefined) ?? {}) };
    tables[id] = value;
    settings.pltsim_input_tables = tables;
  });
  return <div className="plant-simulation-editor">
    {direction !== 'incoming' && <SettingsSection title="Model">
    {field('model_path')}
    </SettingsSection>}
    {direction !== 'incoming' && <SettingsSection title={direction ? 'Send data to Plant Simulation' : 'Incoming records'}>
    {field('send_input_data')}
    {Boolean(component.settings.send_input_data) && sources.map(source => (
      <label className="field" key={source.id}>
        <span>{source.name} DataTable</span>
        <Input
          type="text"
          value={String(configuredTables?.[source.id] ?? (sources.length === 1 ? component.settings.pltsim_data_table_write ?? '' : ''))}
          disabled={disabled}
          placeholder=".Models.Model.DataTable"
          onChange={event => updateInput(source.id, event.target.value)}
        />
      </label>
    ))}
    {Boolean(component.settings.send_input_data) && sources.length === 0 && <p className="settings-section-help">Connect an upstream data node to configure its destination DataTable.</p>}
    {Boolean(component.settings.send_input_data) && sources.length > 0 &&
      <small>Each incoming source is written to its configured DataTable. Leave a path empty to skip writing that source.</small>}
    {direction && Boolean(component.settings.send_input_data) && sources.length === 0 && field('pltsim_data_table_write')}
    </SettingsSection>}
    {direction !== 'incoming' && <><SettingsSection title="Simulation start">
    {field('custom_sim_start_mode')}
    {Boolean(component.settings.custom_sim_start_mode) && field('custom_sim_start_simtalk')}
    {!component.settings.custom_sim_start_mode && <p className="muted">Uses pyplantsim.run_simulation().</p>}
    </SettingsSection><SettingsSection title="Completion">
    {field('custom_sim_end_mode')}
    {Boolean(component.settings.custom_sim_end_mode) && field('custom_sim_end_value_path')}
    {!component.settings.custom_sim_end_mode && <p className="muted">Waits for the simulation finished event.</p>}
    </SettingsSection><SettingsSection title="Runtime">
    {field('pltsim_show_simulation')}
    {field('pltsim_version')}
    {field('pltsim_license')}
    {field('event_controller_path')}
    {field('simulation_timeout_seconds')}
  </SettingsSection></>}
    {direction !== 'outgoing' && <SettingsSection title="Output records">
      {field('pltsim_data_table_return')}
    </SettingsSection>}
  </div>;
}
