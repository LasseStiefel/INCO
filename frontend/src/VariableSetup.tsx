import { useRef, useState, type Ref } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Dialog, DialogContent, DialogDescription, DialogTitle, DialogTrigger } from '@/components/ui/dialog';
import { api } from './api';

const validName = (name: string) => /^[A-Za-z_][A-Za-z0-9_]*$/.test(name.trim());

export function useSaveVariable() {
  const client = useQueryClient();
  return async (name: string, value: string) => {
    await api(`/system-variables/${encodeURIComponent(name.trim())}`, 'PUT', { value });
    await Promise.all(['system-variables', 'project-variables'].map(key => client.invalidateQueries({ queryKey: [key] })));
  };
}

export function VariableFields({ name, value, setName, setValue, save, busy, valueRef }: {
  name: string;
  value: string;
  setName: (name: string) => void;
  setValue: (value: string) => void;
  save: () => void;
  busy: boolean;
  valueRef: Ref<HTMLInputElement>;
}) {
  return (
    <form className="package-install" onSubmit={event => {
      event.preventDefault();
      if (!busy && validName(name) && value.length > 0) save();
    }}>
      <Input aria-label="Variable name" placeholder="API_KEY" value={name}
        onChange={event => setName(event.target.value)} autoComplete="off" disabled={busy} />
      <Input ref={valueRef} aria-label="Variable value" placeholder="Value" type="password" value={value}
        onChange={event => setValue(event.target.value)} autoComplete="off" disabled={busy} />
      <Button type="submit" disabled={busy || !validName(name) || !value.length}>Save</Button>
    </form>
  );
}

export function MissingVariableAction({ variable, disabled }: { variable: string; disabled?: boolean }) {
  const key = variable.trim();
  const availability = useQuery({
    queryKey: ['system-variables', 'availability', key],
    queryFn: ({ signal }) => api<{ available: boolean }>(
      `/system-variables/${encodeURIComponent(key)}/availability`, 'GET', undefined, signal),
    enabled: validName(key),
  });
  const saveVariable = useSaveVariable();
  const [open, setOpen] = useState(false);
  const [name, setName] = useState('');
  const [value, setValue] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const valueRef = useRef<HTMLInputElement>(null);

  async function save() {
    setBusy(true);
    setError('');
    try {
      await saveVariable(name, value);
      setValue('');
      setOpen(false);
    } catch (failure) { setError((failure as Error).message); }
    finally { setBusy(false); }
  }

  return (
    <Dialog open={open} onOpenChange={next => {
      if (busy) return;
      if (next) setName(key);
      setValue('');
      setError('');
      setOpen(next);
    }}>
      {validName(key) && availability.data?.available === false && <DialogTrigger asChild>
        <Button type="button" variant="outline" size="sm" disabled={disabled}
          aria-label={`Add value for ${key}`}>Add value</Button>
      </DialogTrigger>}
      <DialogContent className="variable-setup-dialog" onOpenAutoFocus={event => { event.preventDefault(); valueRef.current?.focus(); }}>
        <DialogTitle>Add system variable</DialogTitle>
        <DialogDescription>Save the value in this workspace.</DialogDescription>
        <VariableFields {...{ name, value, setName, setValue, busy, valueRef }} save={() => void save()} />
        {error && <p role="alert">{error}</p>}
      </DialogContent>
    </Dialog>
  );
}
