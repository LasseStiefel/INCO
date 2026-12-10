import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { Button } from '@/components/ui/button';
import { useState } from 'react';
import { Database, GitBranch, KeyRound, SunMedium, Terminal, Settings as SettingsIcon } from './icons';
import { PythonEnvironment } from './PythonEnvironment';
import { SystemVariables } from './SystemVariables';
import { useConfirmation } from './ConfirmDialog';
import { useAppearance } from './useAppearance';
import { api, openProjectFolder } from './api';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';

const sections = [
  { group: 'Project', id: 'overview', label: 'Overview & trust', icon: GitBranch, render: ProjectOverview },
  { group: 'Project', id: 'python', label: 'Python environment', icon: Terminal, render: PythonEnvironment },
  { group: 'Application', id: 'preferences', label: 'Startup', icon: SettingsIcon, render: StartupChoice },
  { group: 'Application', id: 'appearance', label: 'Appearance', icon: SunMedium, render: Appearance },
  { group: 'Application', id: 'editor', label: 'Editor & windows', icon: SettingsIcon, render: EditorPreferences },
  { group: 'Application', id: 'variables', label: 'Local variables', icon: KeyRound, render: SystemVariables },
  { group: 'Application', id: 'history', label: 'Run history', icon: Database, render: RunHistoryPreferences },
  { group: 'Application', id: 'about', label: 'About & diagnostics', icon: SettingsIcon, render: About },
] as const;

type ProjectLocation = { projectPath: string | null; projectFolder: string | null };

function ProjectOverview({ reviewMode }: { reviewMode?: boolean }) {
  const workspace = useQuery({ queryKey: ['workspace'], queryFn: () => api<ProjectLocation>('/workspace') });
  const project = workspace.data;
  return (
    <div className="preferences-card">
      <div>
        <h3>{project?.projectPath?.split(/[\\/]/).pop() || 'Unsaved project'}</h3>
        <p>{project?.projectPath ? reviewMode ? 'In review' : 'Trusted for this opening' : 'Save the project to give it a folder for its files and Python environment.'}</p>
      </div>
      {project?.projectFolder && <div className="settings-row">
        <div><strong>Project folder</strong><code className="resolved-file-path">{project.projectFolder}</code></div>
        {window.chrome?.webview && <Button variant="outline" onClick={openProjectFolder}>Open folder</Button>}
      </div>}
      {workspace.isError && <p role="alert">{workspace.error.message}</p>}
    </div>
  );
}

function RunHistoryPreferences() {
  const client = useQueryClient();
  const confirm = useConfirmation(state => state.open);
  const history = useQuery({
    queryKey: ['run-history'],
    queryFn: () => api<{ entries: unknown[]; keepRecordPreviews: boolean }>('/runs/history'),
  });
  const refresh = () => client.invalidateQueries({ queryKey: ['run-history'] });
  const save = useMutation({
    mutationFn: (keepRecordPreviews: boolean) => api('/runs/history/preferences', 'PUT', { keepRecordPreviews }),
    onSuccess: refresh,
  });
  const clear = useMutation({ mutationFn: () => api('/runs/history', 'DELETE'), onSuccess: refresh });
  return <div className="preferences-card">
    <p>SimBridge keeps the last 20 finished runs on this computer. Optional record previews expire when you close the app.</p>
    <label className="check-row"><input type="checkbox" checked={history.data?.keepRecordPreviews ?? false}
      disabled={!history.data || save.isPending} onChange={event => save.mutate(event.target.checked)} />
      Keep record previews for this session
    </label>
    <div><Button variant="destructive" disabled={!history.data?.entries.length || clear.isPending}
      onClick={() => confirm({
        title: 'Clear run history?', message: 'Remove saved history and retained previews from this application.',
        confirmLabel: 'Clear history', onConfirm: () => clear.mutate(),
      })}>Clear history</Button></div>
    {(history.error || save.error || clear.error) && <p role="alert">{(history.error || save.error || clear.error)?.message}</p>}
  </div>;
}

function About() {
  const diagnostics = useQuery({
    queryKey: ['diagnostics'],
    queryFn: () => api<{ version: string; workspace: string; runtime: string; os: string; pythonAvailable: boolean; workflowRunning: boolean }>('/diagnostics'),
    refetchInterval: 3000,
  });
  const [message, setMessage] = useState('');
  const [manualCopy, setManualCopy] = useState('');
  const data = diagnostics.data;
  const details = data ? [
    'SimBridge ' + data.version, 'Workspace ' + data.workspace, 'Runtime ' + data.runtime, data.os,
    'Project Python ' + (data.pythonAvailable ? 'installed' : 'unavailable'),
    'Workflow ' + (data.workflowRunning ? 'running' : 'idle'),
  ].join('\n') : '';
  return <div className="preferences-card">
    <div><strong>Application updates</strong><p>Install the first signed version manually to enable automatic updates. Download the installer from the <a href="https://github.com/LasseStiefel/SimBridge/releases" target="_blank" rel="noopener noreferrer">SimBridge releases page on GitHub</a>.</p></div>
    {details && <pre className="resolved-file-path" style={{ whiteSpace: 'pre-wrap' }}>{details}</pre>}
    {diagnostics.error && <p role="alert">{diagnostics.error.message}</p>}
    <div><Button variant="outline" disabled={!details} onClick={async () => {
      try { await navigator.clipboard.writeText(details); setMessage('Diagnostics copied.'); setManualCopy(''); }
      catch { setManualCopy(details); setMessage('Select the details and copy them.'); }
    }}>Copy diagnostics</Button></div>
    {message && <p role="status">{message}</p>}
    {manualCopy && <textarea aria-label="Diagnostic details" value={manualCopy} readOnly />}
  </div>;
}

function Appearance() {
  const { preference, save } = useAppearance();
  const disabled = !preference.data || save.isPending;
  return <div className="preferences-card">
    <label className="settings-row"><span><strong>Theme</strong><small>Use the Windows theme or choose your own.</small></span>
      <NativeSelect value={preference.data?.theme ?? 'system'} disabled={disabled}
        onChange={event => save.mutate({ theme: event.target.value as 'system' | 'light' | 'dark' })}>
        <NativeSelectOption value="system">System</NativeSelectOption><NativeSelectOption value="light">Light</NativeSelectOption><NativeSelectOption value="dark">Dark</NativeSelectOption>
      </NativeSelect>
    </label>
    <label className="settings-row"><span><strong>UI scale</strong><small>Resizes controls and text. The workflow canvas has its own zoom.</small></span>
      <NativeSelect value={preference.data?.scale ?? 100} disabled={disabled}
        onChange={event => save.mutate({ scale: Number(event.target.value) })}>
        {[80, 90, 100, 110, 120, 130].map(scale => <NativeSelectOption key={scale} value={scale}>{scale}%</NativeSelectOption>)}
      </NativeSelect>
    </label>
    {(preference.error || save.error) && <p role="alert">{(preference.error || save.error)?.message}</p>}
  </div>;
}

function EditorPreferences() {
  type View = { snapToGrid?: boolean; snapToNode?: boolean };
  const client = useQueryClient();
  const preferences = useQuery({ queryKey: ['view-preferences'], queryFn: () => api<View>('/view-preferences') });
  const save = useMutation({
    mutationFn: (change: View) => api<View>('/view-preferences', 'PUT', change),
    onSuccess: value => client.setQueryData(['view-preferences'], value),
  });
  const disabled = !preferences.data || save.isPending;
  return <div className="preferences-card">
    <h3>Canvas</h3>
    <label className="check-row"><input type="checkbox" checked={preferences.data?.snapToGrid ?? true} disabled={disabled}
      onChange={event => save.mutate({ snapToGrid: event.target.checked })} />Snap nodes to grid</label>
    <p>Aligns node positions to the grid when you drag them.</p>
    <label className="check-row"><input type="checkbox" checked={preferences.data?.snapToNode ?? true} disabled={disabled}
      onChange={event => save.mutate({ snapToNode: event.target.checked })} />Keep selected node in view</label>
    <p>Pans the canvas to reveal the selected node while preserving its zoom level.</p>
    {(preferences.error || save.error) && <p role="alert">{(preferences.error || save.error)?.message}</p>}
    <ConnectorWindowPreference />
  </div>;
}

function StartupChoice() {
  const client = useQueryClient();
  const startup = useQuery({ queryKey: ['startup-choice'], queryFn: () => api<{ choice: string }>('/project/startup') });
  const save = useMutation({
    mutationFn: (choice: string) => api<{ choice: string }>('/project/startup', 'PUT', { choice }),
    onSuccess: value => client.setQueryData(['startup-choice'], value),
  });
  return <div className="preferences-card"><label className="settings-row">
    <span><strong>When SimBridge opens</strong><small>Choose what appears on startup.</small></span>
    <NativeSelect value={startup.data?.choice ?? 'reopen'} disabled={!startup.data || save.isPending}
      onChange={event => save.mutate(event.target.value)}>
      <NativeSelectOption value="reopen">Reopen last project</NativeSelectOption>
      <NativeSelectOption value="blank">Start with a blank workflow</NativeSelectOption>
      <NativeSelectOption value="ask">Ask at startup</NativeSelectOption>
    </NativeSelect>
  </label>{(startup.error || save.error) && <p role="alert">{(startup.error || save.error)?.message}</p>}</div>;
}

function ConnectorWindowPreference() {
  const client = useQueryClient();
  const preferences = useQuery({
    queryKey: ['view-preferences'],
    queryFn: () => api<{ connectorSettingsModal: boolean }>('/view-preferences'),
  });
  const save = useMutation({
    mutationFn: (connectorSettingsModal: boolean) =>
      api<{ connectorSettingsModal: boolean }>('/view-preferences', 'PUT', { connectorSettingsModal }),
    onSuccess: result => client.setQueryData(['view-preferences'], result),
  });
  return <div className="settings-subsection">
      <h3>Connector settings windows</h3>
      <label className="check-row">
        <input type="checkbox" checked={preferences.data?.connectorSettingsModal ?? false}
          disabled={!preferences.data || save.isPending}
          onChange={event => save.mutate(event.target.checked)} />
        Block the rest of the app while connector settings are open
      </label>
      {preferences.isPending && <p role="status">Loading window preference…</p>}
      {save.isPending && <p role="status">Saving preference…</p>}
      {preferences.isError && <div>
        <p role="alert">Could not load preferences. {preferences.error.message}</p>
        <Button variant="outline" onClick={() => void preferences.refetch()}>Retry</Button>
      </div>}
      {save.isError && <p role="alert">Could not save this preference. {save.error.message}</p>}
    </div>;
}

export type SettingsSectionId = (typeof sections)[number]['id'];

export function Settings({ section, setSection, reviewMode, onTrust, onResetLayout }: {
  section: SettingsSectionId;
  setSection: (section: SettingsSectionId) => void;
  reviewMode?: boolean;
  onTrust?: () => void;
  onResetLayout: () => void;
}) {
  const selected = sections.find((item) => item.id === section)!;
  const Content = selected.render;

  return (
    <section className="settings-page">
      <header className="settings-heading"><h1>Settings</h1></header>
      {reviewMode && <div role="alert" className="settings-trust-notice">
        <div><strong>Workflow in review mode</strong><p>Trust this workflow to allow runs, scripts, and external connections.</p></div>
        <Button variant="destructive" onClick={onTrust}>Trust workflow</Button>
      </div>}
      <div className="settings-layout">
        <nav className="settings-nav" aria-label="Settings sections">
          {(['Project', 'Application'] as const).map(group => (
            <div className="settings-nav-group" key={group}>
              <h2>{group}</h2>
              {sections.filter(item => item.group === group).map(item => (
            <Button
              key={item.id}
              variant={section === item.id ? 'secondary' : 'ghost'}
              aria-current={section === item.id ? 'page' : undefined}
              onClick={() => setSection(item.id)}
            >
              <item.icon size={17} />
              <span>{item.label}</span>
            </Button>
              ))}
            </div>
          ))}
        </nav>
        <div className="settings-content" key={section}>
          <div className="settings-section-title"><h2>{selected.label}</h2></div>
          <Content reviewMode={reviewMode} />
          {section === 'editor' && <div className="preferences-card mt-4">
            <div className="settings-row">
              <div><h3>Window and panel layout</h3><p>Restore the default window size and editor panels.</p></div>
              <Button variant="outline" onClick={onResetLayout}>Reset layout</Button>
            </div>
          </div>}
        </div>
      </div>
    </section>
  );
}
