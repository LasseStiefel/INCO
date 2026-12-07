import { Button } from '@/components/ui/button';
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { Input } from '@/components/ui/input';
import { Plus, Trash2 } from './icons';
import type { JsonFiddlerSettings } from './types';

type Streams = { id: string; name: string; columns: string[] }[];

export function FiddlerMergeSettings({ streams, settings, disabled, update }: {
  streams: Streams;
  settings: JsonFiddlerSettings;
  disabled: boolean;
  update: (change: (settings: JsonFiddlerSettings) => void) => void;
}) {
  const activeSources = settings.input_paths.map(value => value.slice(5)).filter(id => streams.some(stream => stream.id === id));
  const left = activeSources[0] ?? streams[0].id;
  const right = activeSources.find(id => id !== left) ?? streams.find(stream => stream.id !== left)!.id;
  const outputColumns = [...new Set([
    ...streams.flatMap(stream => stream.columns),
    ...settings.append_columns.map(mapping => mapping.output_column).filter(Boolean),
  ])];
  const options = streams.map(stream => <NativeSelectOption key={stream.id} value={stream.id}>{stream.name}</NativeSelectOption>);
  const updateMapping = (id: string, values: Partial<JsonFiddlerSettings['append_columns'][number]>) =>
    update(current => {
      const mapping = current.append_columns.find(item => item.id === id);
      if (mapping) Object.assign(mapping, values);
    });

  return (
    <div className="grid min-w-0 gap-3">
      <label className="field">
        <span>Combine incoming streams</span>
        <NativeSelect aria-label="Combine incoming streams" value={settings.merge_mode} disabled={disabled} onChange={event => {
          const mode = event.target.value as JsonFiddlerSettings['merge_mode'];
          update(current => {
            current.merge_mode = mode;
            current.input_paths = mode === 'select' ? [`node:${left}`] : mode === 'join' ? [`node:${left}`, `node:${right}`] : [];
          });
        }}>
          <NativeSelectOption value="append">Append rows</NativeSelectOption>
          <NativeSelectOption value="join">Join columns by key</NativeSelectOption>
          <NativeSelectOption value="select">Use one stream</NativeSelectOption>
        </NativeSelect>
      </label>
      {settings.merge_mode === 'select' && (
        <label className="field">
          <span>Input stream</span>
          <NativeSelect aria-label="Input stream" value={activeSources[0] ?? ''} disabled={disabled} onChange={event => {
            update(current => { current.input_paths = [`node:${event.target.value}`]; });
          }}>
            <NativeSelectOption value="" disabled>Choose a stream</NativeSelectOption>
            {options}
          </NativeSelect>
        </label>
      )}
      {settings.merge_mode === 'join' && <>
        <div className="grid grid-cols-2 gap-2">
          <label className="field"><span>Left stream</span>
            <NativeSelect aria-label="Left stream" value={left} disabled={disabled} onChange={event => {
              const selected = event.target.value;
              update(current => { current.input_paths = [`node:${selected}`, `node:${selected === right ? left : right}`]; });
            }}>{options}</NativeSelect>
          </label>
          <label className="field"><span>Right stream</span>
            <NativeSelect aria-label="Right stream" value={right} disabled={disabled} onChange={event => {
              const selected = event.target.value;
              update(current => { current.input_paths = [`node:${selected === left ? right : left}`, `node:${selected}`]; });
            }}>{options}</NativeSelect>
          </label>
          <label className="field"><span>Left key</span><Input value={settings.join_left_key} disabled={disabled} onChange={event => update(current => { current.join_left_key = event.target.value; })} /></label>
          <label className="field"><span>Right key</span><Input value={settings.join_right_key} disabled={disabled} onChange={event => update(current => { current.join_right_key = event.target.value; })} /></label>
        </div>
        <label className="field"><span>Match rows</span>
          <NativeSelect aria-label="Match rows" value={settings.join_type} disabled={disabled} onChange={event => update(current => { current.join_type = event.target.value as JsonFiddlerSettings['join_type']; })}>
            <NativeSelectOption value="left">Keep all left rows</NativeSelectOption>
            <NativeSelectOption value="inner">Matched rows only</NativeSelectOption>
            <NativeSelectOption value="full">Keep rows from both sides</NativeSelectOption>
          </NativeSelect>
        </label>
      </>}
      {settings.merge_mode === 'append' && <>
        <p className="text-muted-foreground">Each stream appends all its columns by default. Add mappings to keep specific columns. Give columns from different streams the same output name to align them.</p>
        {streams.map(stream => {
          const mappings = settings.append_columns.filter(mapping => mapping.source_id === stream.id);
          return (
            <fieldset key={stream.id} className="grid min-w-0 gap-2 rounded-md border p-2">
              <legend className="px-1 font-medium">{stream.name}</legend>
              {mappings.map(mapping => (
                <div key={mapping.id} className="grid min-w-0 grid-cols-[minmax(0,1fr)_minmax(0,1fr)_auto] items-end gap-2">
                  <label className="field"><span>Input column</span>
                    <Input list={`input-${mapping.id}`} disabled={disabled} value={mapping.input_column}
                      onChange={event => updateMapping(mapping.id, { input_column: event.target.value })} />
                  </label>
                  <label className="field"><span>Output column</span>
                    <Input list={`output-${mapping.id}`} disabled={disabled} value={mapping.output_column}
                      placeholder={mapping.input_column || 'Same name'}
                      onChange={event => updateMapping(mapping.id, { output_column: event.target.value })} />
                  </label>
                  <Button type="button" variant="ghost" className="size-8" disabled={disabled}
                    aria-label={`Remove column mapping for ${stream.name}`}
                    onClick={() => update(current => { current.append_columns = current.append_columns.filter(item => item.id !== mapping.id); })}>
                    <Trash2 size={14} />
                  </Button>
                  <datalist id={`input-${mapping.id}`}>{stream.columns.map(column => <option key={column} value={column} />)}</datalist>
                  <datalist id={`output-${mapping.id}`}>{outputColumns.map(column => <option key={column} value={column} />)}</datalist>
                </div>
              ))}
              <Button type="button" variant="outline" size="sm" className="justify-self-start"
                disabled={disabled} aria-label={`Add column mapping for ${stream.name}`}
                onClick={() => update(current => { current.append_columns.push({ id: crypto.randomUUID(), source_id: stream.id, input_column: '', output_column: '' }); })}>
                <Plus size={14} /> Add column mapping
              </Button>
            </fieldset>
          );
        })}
      </>}
    </div>
  );
}
