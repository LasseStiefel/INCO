import { ResolvedFilePath } from './ResolvedFilePath';
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { Input } from '@/components/ui/input';
import { useQuery } from '@tanstack/react-query';
import { api } from './api';

export function OutputDestination({ mode, path, onChange, disabled, existingLabel = 'Overwrite existing JSON file' }: {
  mode: 'auto' | 'overwrite' | 'create'; path: string;
  onChange: (mode: 'auto' | 'overwrite' | 'create', path: string) => void; disabled?: boolean; existingLabel?: string;
}) {
  const files = useQuery({ queryKey: ['table-files'], queryFn: () => api<string[]>('/data/table-files') });
  const current = path.replace(/\\/g, '/');
  return <div className="output-destination">
    <label className="field"><span>Destination</span>
      <NativeSelect value={mode} disabled={disabled} onChange={event => onChange(event.target.value as 'auto' | 'overwrite' | 'create', event.target.value === 'auto' ? path : '')}>
        <NativeSelectOption value="auto">Create or replace</NativeSelectOption>
        <NativeSelectOption value="overwrite">{existingLabel}</NativeSelectOption>
        <NativeSelectOption value="create">Create new JSON file</NativeSelectOption>
      </NativeSelect>
    </label>
    {mode === 'overwrite' ? <label className="field"><span>Existing file in the project folder</span>
      <NativeSelect value={current} disabled={disabled || files.isLoading} onChange={event => onChange(mode, event.target.value)}>
        <NativeSelectOption value="">Select a table file…</NativeSelectOption>
        {current && !files.data?.includes(current) && <NativeSelectOption value={current}>{current} (not available)</NativeSelectOption>}
        {files.data?.map(file => <NativeSelectOption key={file} value={file}>{file}</NativeSelectOption>)}
      </NativeSelect>
      {files.isError && <small>Could not load files from the project folder.</small>}
    </label> : <label className="field"><span>{mode === 'auto' ? 'File path in the project folder' : 'New file path in the project folder'}</span>
      <Input value={path} disabled={disabled} placeholder="new_table.json" onChange={event => onChange(mode, event.target.value)} />
      <small>{mode === 'auto' ? 'Create the file if missing; atomically replace it on later runs.' : 'Use a .json filename. The run will stop if the file already exists.'}</small>
    </label>}
    <ResolvedFilePath path={path} kind="data" />
  </div>;
}
