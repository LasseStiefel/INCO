import { MissingVariableAction } from './VariableSetup';
import { ResolvedFilePath } from './ResolvedFilePath';
import { Checkbox } from '@/components/ui/checkbox';
import { Button } from '@/components/ui/button';
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { Input } from '@/components/ui/input';
import type { Component } from './types';
import type { EditConnectorSettings } from './connectorPipeline';

type Profile = { Id: string; Name: string; Provider: string; Host: string; Port: number;
  Database: string; Username: string; Password?: string; PasswordEnvironmentVariable?: string;
  IntegratedSecurity: boolean; UseTls: boolean; FilePath: string };
export function SqlEditor({ component, disabled, editSettings: change }: { component: Component; disabled: boolean; editSettings: EditConnectorSettings }) {
  const profiles = (component.settings.profiles ?? []) as Profile[];
  const selected = profiles.find(p => p.Id === component.settings.profile_id);
  const update = (values: Partial<Profile>) => change(s => {
    s.profiles = profiles.map(p => p.Id === selected?.Id ? { ...p, ...values } : p);
  });
  const field = (key: keyof Profile, label: string, type = 'text') => (
    <label className="field" key={key}><span>{label}</span><Input disabled={disabled} type={type}
      value={String(selected?.[key] ?? '')} onChange={e => update({ [key]: type === 'number' ? Number(e.target.value) : e.target.value })} /></label>
  );
  return <div className="sql-editor">
    <label className="field"><span>Operation mode</span>
      <NativeSelect aria-label="Operation mode" disabled={disabled}
        value={String(component.settings.operation_mode ?? 'read')}
        onChange={event => change(s => { s.operation_mode = event.target.value; })}>
        <NativeSelectOption value="read">Read result set</NativeSelectOption>
        <NativeSelectOption value="write">Write and report rows affected</NativeSelectOption>
      </NativeSelect>
      <small>Use a read-only database account to enforce read access.</small>
    </label>
    <label className="field"><span>Connection profile</span><NativeSelect aria-label="Connection profile" disabled={disabled}
      value={String(component.settings.profile_id ?? '')} onChange={e => change(s => { s.profile_id = e.target.value; })}>
      <NativeSelectOption value="" disabled>Select profile</NativeSelectOption>
      {profiles.map(p => <NativeSelectOption key={p.Id} value={p.Id}>{p.Name}</NativeSelectOption>)}
    </NativeSelect></label>
    <div className="button-row">
      <Button variant="outline" size="sm" disabled={disabled} onClick={() => change(s => {
        const p: Profile = { Id: crypto.randomUUID(), Name: 'New connection', Provider: 'sqlite', Host: 'localhost', Port: 5432,
          Database: '', Username: '', Password: '', IntegratedSecurity: false, UseTls: true, FilePath: '' };
        s.profiles = [...profiles, p]; s.profile_id = p.Id;
      })}>Add profile</Button>
      <Button variant="outline" size="sm" disabled={disabled || !selected} onClick={() => change(s => {
        const remaining = profiles.filter(p => p.Id !== selected?.Id);
        s.profiles = remaining; s.profile_id = remaining[0]?.Id ?? '';
      })}>Remove profile</Button>
    </div>
    {!selected && <p className="settings-section-help">Add a connection profile, then configure the SQL query below.</p>}
    {selected && <div className="sql-profile-fields">
      {field('Name', 'Profile name')}
      <label className="field"><span>Database type</span><NativeSelect aria-label="Database type" disabled={disabled} value={selected.Provider}
        onChange={e => update({ Provider: e.target.value, Port: e.target.value === 'sqlserver' ? 1433 : 5432 })}>
        <NativeSelectOption value="sqlite">SQLite</NativeSelectOption><NativeSelectOption value="postgresql">PostgreSQL</NativeSelectOption><NativeSelectOption value="sqlserver">SQL Server</NativeSelectOption>
      </NativeSelect></label>
      {selected.Provider === 'sqlite' ? <>{field('FilePath', 'SQLite database file')}<ResolvedFilePath path={selected.FilePath ?? ''} /></> : <>
        {field('Host', 'Host')}{field('Port', 'Port', 'number')}{field('Database', 'Database')}
        {selected.Provider === 'sqlserver' && <label className="check-row"><Checkbox disabled={disabled}
          checked={selected.IntegratedSecurity} onCheckedChange={checked => update({ IntegratedSecurity: checked === true })} />Windows authentication</label>}
        {!(selected.Provider === 'sqlserver' && selected.IntegratedSecurity) && <>
          {field('Username', 'Username')}
          <div className="secret-variable-field">
            {field('PasswordEnvironmentVariable', 'Password variable name')}
            <MissingVariableAction variable={selected.PasswordEnvironmentVariable ?? ''} disabled={disabled} />
          </div>
          {field('Password', 'Store a new password in this workspace', 'password')}
          <p className="settings-section-help">Recipients set the password variable in Settings → System variables.</p>
        </>}
        <label className="check-row"><Checkbox disabled={disabled} checked={selected.UseTls}
          onCheckedChange={checked => update({ UseTls: checked === true })} />TLS with certificate validation</label>
      </>}
    </div>}
  </div>;
}
