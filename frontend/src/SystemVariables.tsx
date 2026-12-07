import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from './api';
import { useSaveVariable, VariableFields } from './VariableSetup';

export function SystemVariables() {
  const client = useQueryClient();
  const variables = useQuery({
    queryKey: ['system-variables'],
    queryFn: () => api<string[]>('/system-variables'),
  });
  const projectVariables = useQuery({
    queryKey: ['project-variables'],
    queryFn: () => api<{ required: string[]; missing: string[] }>('/project/variables'),
  });
  const [name, setName] = useState('');
  const [value, setValue] = useState('');
  const valueRef = useRef<HTMLInputElement>(null);
  const saveVariable = useSaveVariable();
  const fillName = (variable: string) => {
    setName(variable);
    setValue('');
    setMessage('');
    valueRef.current?.focus();
    valueRef.current?.scrollIntoView({ block: 'nearest' });
  };
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState('');
  const save = async () => {
    setBusy(true);
    try {
      await saveVariable(name, value);
      setName('');
      setValue('');
      setMessage('Variable saved. Connectors and scripts can now reference it.');
    } catch (error) {
      setMessage((error as Error).message);
    } finally {
      setBusy(false);
    }
  };
  const remove = async (variable: string) => {
    setBusy(true);
    try {
      await api(`/system-variables/${encodeURIComponent(variable)}`, 'DELETE');
      setMessage(`${variable} removed.`);
      await Promise.all(['system-variables', 'project-variables'].map(key => client.invalidateQueries({ queryKey: [key] })));
    } catch (error) {
      setMessage((error as Error).message);
    } finally {
      setBusy(false);
    }
  };
  return (
    <section className="python-environment-page">
      <p>Set values for connectors and scripts on this computer. Projects carry the variable names. Values are stored in the application’s local .env file.</p>
      {!!projectVariables.data?.required.length && <Card className="workspace-card python-env-card">
        <h2>Required by this project</h2>
        <ul>
          {projectVariables.data.required.map(variable => (
            <li key={variable} className="python-env-actions">
              <code>{variable}</code>
              {projectVariables.data.missing.includes(variable)
                ? <Button type="button" variant="outline" size="sm" disabled={busy}
                    aria-label={`Add value for ${variable}`} onClick={() => fillName(variable)}>Add value</Button>
                : <span>Available</span>}
            </li>
          ))}
        </ul>
      </Card>}
      <Card className="workspace-card python-env-card">
        <h2>Add or replace a variable</h2>
        <VariableFields {...{ name, value, setName, setValue, busy, valueRef }} save={() => void save()} />
        {message && <p role="status">{message}</p>}
      </Card>
      <Card className="workspace-card python-env-card saved-variables">
        <h2>Saved variables</h2>
        {variables.data?.length ? (
          variables.data.map((variable) => (
            <div className="python-env-actions" key={variable}>
              <strong>{variable}</strong>
              <Button
                variant="outline"
                disabled={busy}
                onClick={() => fillName(variable)}
              >
                Replace
              </Button>
              <Button variant="destructive" disabled={busy} onClick={() => void remove(variable)}>
                Delete
              </Button>
            </div>
          ))
        ) : (
          <p>No variables saved.</p>
        )}
      </Card>
    </section>
  );
}
