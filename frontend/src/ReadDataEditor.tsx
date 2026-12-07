import { ResolvedFilePath } from './ResolvedFilePath';
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { useQuery } from '@tanstack/react-query';
import { api } from './api';
import { Input } from '@/components/ui/input';
import type { EditConnectorSettings } from './connectorPipeline';
import type { Component } from './types';

export function ReadDataEditor({ component, disabled, editSettings }: { component: Component; disabled: boolean; editSettings: EditConnectorSettings }) {
  const files = useQuery({ queryKey: ['connector-json-files'], queryFn: async () =>
    (await api<{ name: string }[]>('/data')).map(file => file.name.replace(/\\/g, '/')) });
  const path = String(component.settings.input_path ?? '');
  const current = path.replace(/\\/g, '/');

  return <div className="read-data-editor">
    <label className="field">
      <span>JSON source file</span>
      <NativeSelect value={current} disabled={disabled || files.isLoading}
        onChange={event => editSettings(settings => {
          settings.input_path = event.target.value ? event.target.value : '';
        })}>
        <NativeSelectOption value="">Select a JSON file…</NativeSelectOption>
        {current && !files.data?.includes(current) && <NativeSelectOption value={current}>{current} (not available)</NativeSelectOption>}
        {files.data?.map(file => <NativeSelectOption key={file} value={file}>{file}</NativeSelectOption>)}
      </NativeSelect>
      {files.isError && <small>Could not load JSON files from the project folder.</small>}
    </label>
    <label className="field"><span>Source path in the project folder</span><Input value={path} disabled={disabled}
      onChange={event => editSettings(settings => { settings.input_path = event.target.value; })} /></label>
    <ResolvedFilePath path={path} kind="data" />
  </div>;
}
