import { DropdownMenu } from 'radix-ui';
import { Button } from '@/components/ui/button';
import { Badge } from '@/components/ui/badge';
import { useCallback, useEffect, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Database,
  GitBranch,
  LoaderCircle,
  Moon,
  PanelBottom,
  Redo2,
  Save,
  Square,
  SunMedium,
  Terminal,
  Settings as SettingsIcon,
  Trash2,
  Undo2,
  X,
} from './icons';
import { api, pickProjectOpen } from './api';
import { Editor } from './Editor';
import { Settings, type SettingsSectionId } from './Settings';
import { ConfirmDialog, chooseProjectAction, confirmComponentDeletion, useConfirmation } from './ConfirmDialog';
import { DataExplorer, RunLog } from './Pages';
import { useWorkspace } from './store';
import { useDraftRecovery } from './useDraftRecovery';
import { useAppearance } from './useAppearance';
import { useProjectCommands } from './useProjectCommands';
import type { Definition, Run, StartSchedule, Workflow } from './types';
import './shell.css';

type Page = 'workflow' | 'data' | 'settings' | 'logs';
export function App() {
  const [workflowControls, setWorkflowControls] = useState<HTMLDivElement | null>(null);
  const [canvasSettings, setCanvasSettings] = useState<HTMLDivElement | null>(null);
  const [page, setPage] = useState<Page>('workflow');
  const [settingsSection, setSettingsSection] = useState<SettingsSectionId>('overview');
  const openHistorySettings = () => {
    setSettingsSection('history');
    setPage('settings');
    setVisited(pages => pages.includes('settings') ? pages : [...pages, 'settings']);
  };
  const [visited, setVisited] = useState<Page[]>(['workflow']);
  const [message, setMessage] = useState('');
  const defaultLayout = { paletteWidth: 238, inspectorWidth: 360, showLogs: false };
  const [layout, setLayout] = useState(defaultLayout);
  const layoutEdited = useRef(false);
  const layoutWrites = useRef(Promise.resolve());
  const layoutTimer = useRef<number | undefined>(undefined);
  const pendingLayout = useRef<typeof layout | null>(null);
  const persistLayout = useCallback(async () => {
    window.clearTimeout(layoutTimer.current);
    const pending = pendingLayout.current;
    pendingLayout.current = null;
    if (pending) {
      layoutWrites.current = layoutWrites.current.then(async () => { await api('/layout', 'PUT', pending); })
        .catch(error => setMessage(error.message));
    }
    await layoutWrites.current;
  }, []);
  const { showLogs } = layout;
  const changeLayout = (change: (current: typeof layout) => typeof layout) => {
    layoutEdited.current = true;
    setLayout(change);
  };
  const setShowLogs = (showLogs: boolean) => changeLayout(current => ({ ...current, showLogs }));
  useEffect(() => {
    const abort = new AbortController();
    void api<typeof layout | null>('/layout', 'GET', undefined, abort.signal).then(result => {
      if (result && !layoutEdited.current) setLayout(result);
    }).catch(error => { if (!abort.signal.aborted) setMessage(error.message); });
    return () => abort.abort();
  }, []);
  useEffect(() => {
    if (!layoutEdited.current) return;
    pendingLayout.current = layout;
    layoutTimer.current = window.setTimeout(() => void persistLayout(), 180);
    return () => window.clearTimeout(layoutTimer.current);
  }, [layout, persistLayout]);
  const [busy, setBusy] = useState(false);
  const [systemDark, setSystemDark] = useState(() => matchMedia('(prefers-color-scheme: dark)').matches);
  const state = useWorkspace();
  const client = useQueryClient();
  const { preference: appearance, save: saveTheme } = useAppearance();
  const darkMode = appearance.data?.theme === 'dark' ||
    ((!appearance.data?.theme || appearance.data.theme === 'system') && systemDark);
  useEffect(() => {
    const media = matchMedia('(prefers-color-scheme: dark)');
    const update = () => setSystemDark(media.matches);
    media.addEventListener('change', update);
    return () => media.removeEventListener('change', update);
  }, []);
  useEffect(() => {
    document.documentElement.style.setProperty('--simbridge-ui-scale', String((appearance.data?.scale ?? 100) / 100));
  }, [appearance.data?.scale]);
  const recent = useQuery({ queryKey: ['recent-projects'],
    queryFn: () => api<{ path: string; name: string; folder: string }[]>('/project/recent') });
  const catalog = useQuery({ queryKey: ['catalog'], queryFn: () => api<Definition[]>('/catalog') });
  const run = useQuery({
    queryKey: ['run'],
    queryFn: async ({ signal }) => {
      const current = client.getQueryData<Run | null>(['run']);
      const query = new URLSearchParams();
      if (current) {
        query.set('runId', current.id);
        query.set('after', String(current.events.at(-1)?.sequence ?? 0));
        query.set('finished', String(current.status !== 'running'));
      }
      const update = await api<{ snapshot: Run; reset: boolean; firstSequence: number } | undefined>('/runs/updates?' + query, 'GET', undefined, signal);
      if (!update) return current ?? null;
      const { snapshot, reset, firstSequence } = update;
      if (!current || reset || current.id !== snapshot.id) return snapshot;
      const eventsChanged = snapshot.events.length > 0 || (current.events[0]?.sequence ?? firstSequence) < firstSequence;
      const dataChanged = Object.keys(snapshot.nodeData ?? {}).length > 0;
      return {
        ...snapshot,
        events: eventsChanged
          ? [...current.events.filter(event => event.sequence >= firstSequence), ...snapshot.events]
          : current.events,
        nodeData: dataChanged ? { ...current.nodeData, ...snapshot.nodeData } : current.nodeData,
      };
    },
    refetchInterval: query => query.state.data?.status === 'running' ? 750 : 2000,
  });
  const startSchedule = useQuery({
    queryKey: ['start-schedule'],
    queryFn: () => api<StartSchedule>('/start-schedule'),
    refetchInterval: 1000,
  });
  const running = run.data?.status === 'running';
  const waitingForRetry = Boolean(run.data?.nodeRetries?.length);
  const workflow = useQuery({
    queryKey: ['workflow'],
    queryFn: ({ signal }) => api<Workflow>('/workflow', 'GET', undefined, signal),
    refetchInterval: running ? 1000 : false,
  });
  const failedScheduledRun = run.data?.recurring && run.data.status === 'failed' ? run.data.id : undefined;
  useEffect(() => {
    if (failedScheduledRun) void client.invalidateQueries({ queryKey: ['workflow'] });
  }, [client, failedScheduledRun]);
  useEffect(() => {
    const current = useWorkspace.getState();
    if (
      workflow.data &&
      (!current.document ||
        (!current.dirty && current.document.revision < workflow.data.revision))
    )
      state.load(workflow.data);
  }, [workflow.data, state.load]);
  const discardDraft = useRef<() => Promise<void>>(async () => {});
  useEffect(() => {
    window.simbridgeConfirmClose = id => {
      if (!useWorkspace.getState().dirty) {
        void persistLayout().then(() => window.chrome?.webview?.postMessage({ type: 'closeConfirmation', id, discard: true }));
        return true;
      }
      void chooseProjectAction({
        title: 'Unsaved changes',
        message: 'Discard unsaved workflow changes and close SimBridge?',
        confirmLabel: 'Discard and close',
        variant: 'destructive',
      }).then(async choice => {
        let discard = choice === 'confirm';
        if (discard) {
          try { await discardDraft.current(); await persistLayout(); }
          catch (error) { setMessage((error as Error).message); discard = false; }
        }
        window.chrome?.webview?.postMessage({ type: 'closeConfirmation', id, discard });
      });
      return true;
    };
    const handler = (event: BeforeUnloadEvent) => {
      if (useWorkspace.getState().dirty) event.preventDefault();
    };
    window.addEventListener('beforeunload', handler);
    return () => {
      delete window.simbridgeConfirmClose;
      window.removeEventListener('beforeunload', handler);
    };
  }, [persistLayout]);
  useEffect(() => {
    void client.invalidateQueries({ queryKey: ['run-history'] });
    if (run.data?.status && run.data.status !== 'running') {
      client.invalidateQueries({ queryKey: ['workflow'] });
      client.invalidateQueries({ queryKey: ['files'] });
      client.invalidateQueries({ queryKey: ['table-files'] });
    }
  }, [run.data?.id, run.data?.status, client]);
  useEffect(() => {
    document.documentElement.style.colorScheme = darkMode ? 'dark' : 'light';
    document.documentElement.classList.toggle('dark', darkMode);
  }, [darkMode]);
  useEffect(() => {
    if (message !== 'Workflow saved and ready to run.') return;
    const timeout = window.setTimeout(() => setMessage(''), 3000);
    return () => window.clearTimeout(timeout);
  }, [message]);
  const notify = useCallback((message: string) => setMessage(message), []);
  const { projectPath, projectReady, isJsonWorkflow, persist, save, saveConnector, saveRetryNode, switchProject } =
    useProjectCommands({ running, setBusy, notify });
  const dataLocation = useQuery({
    queryKey: ['workspace'],
    queryFn: () => api<{ path: string }>('/workspace'),
    enabled: visited.includes('data') || visited.includes('settings'),
  });
  const startup = useQuery({ queryKey: ['startup-choice'], queryFn: () => api<{ choice: string } | null>('/project/startup') });
  const startupHandled = useRef(false);
  const [choosingStartup, setChoosingStartup] = useState(false);
  const [startupResolved, setStartupResolved] = useState(false);
  useEffect(() => {
    if (startupHandled.current || !startup.isSuccess || !projectReady || !state.document) return;
    startupHandled.current = true;
    if (startup.data?.choice !== 'ask' || !projectPath || state.dirty || running) {
      setStartupResolved(true);
      return;
    }
    setChoosingStartup(true);
    void chooseProjectAction({
      title: 'Open a project',
      message: projectPath,
      confirmLabel: 'Reopen last project',
      alternativeLabel: 'Start with a blank workflow',
    }).then(async choice => {
      if (choice === 'alternative') await switchProject();
    }).finally(() => { setChoosingStartup(false); setStartupResolved(true); });
  }, [startup.isSuccess, startup.data, projectReady, projectPath, state.document, state.dirty, running]);
  const draft = useDraftRecovery({
    document: state.document, dirty: state.dirty, projectPath, ready: projectReady && (startupResolved || startup.isError) && !choosingStartup, running, switchProject, notify,
  });
  discardDraft.current = draft.discard;
  const projectName = projectPath?.split(/[\\/]/).pop() || state.document?.name || 'Untitled workflow';
  useEffect(() => {
    document.title = projectName + ' · SimBridge';
  }, [projectName]);
  const trust = useQuery({
    queryKey: ['project-trust'],
    queryFn: () => api<{ state: 'pending' | 'review' | 'trusted' }>('/project/trust'),
  });
  const trustPending = useRef(false);
  const changeTrust = async (trusted: boolean) => {
    try {
      const result = await api<typeof trust.data>('/project/trust', 'PUT', { trusted });
      client.setQueryData(['project-trust'], result);
      void client.invalidateQueries({ queryKey: ['python-environment'] });
    } catch (error) { notify((error as Error).message); }
  };
  useEffect(() => {
    if (!projectReady || (!startupResolved && !startup.isError) || choosingStartup || busy || trust.data?.state !== 'pending' || trustPending.current) return;
    trustPending.current = true;
    void chooseProjectAction({
      title: 'Trust this workflow?',
      message: 'A trusted workflow can run scripts and programs, use credentials, and connect to other systems. Choose Review to inspect it with execution disabled.',
      confirmLabel: 'Trust workflow',
      alternativeLabel: 'Review workflow',
    }).then(choice => changeTrust(choice === 'confirm')).finally(() => { trustPending.current = false; });
  });
  const start = async (nodeId?: string) => {
    if (isJsonWorkflow) {
      const choice = await chooseProjectAction({
        title: 'Save as project before running',
        message: 'Save this workflow as an .inco project to run it. Your source JSON stays intact.',
        confirmLabel: 'Save as project',
      });
      if (choice === 'confirm') await save();
      return;
    }
    if (trust.data?.state !== 'trusted') {
      const choice = await chooseProjectAction({
        title: 'Workflow execution is blocked',
        message: 'Review mode blocks runs and runtime connections. To run this workflow, enable trust at the top of Settings.',
        confirmLabel: 'Open Settings',
      });
      if (choice === 'confirm') {
        setSettingsSection('overview');
        setPage('settings');
        setVisited(pages => pages.includes('settings') ? pages : [...pages, 'settings']);
      }
      return;
    }
    setBusy(true);
    try {
      const document = useWorkspace.getState().dirty
        ? (await persist()).document
        : useWorkspace.getState().document!;
      const result = await api<Run>('/runs', 'POST', { revision: document.revision, nodeId });
      await client.cancelQueries({ queryKey: ['run'] });
      client.setQueryData(['run'], result);
      setShowLogs(true);
      setMessage('');
    } catch (e) {
      notify((e as Error).message);
    } finally {
      setBusy(false);
    }
  };
  const cancel = async () => {
    try {
      await api(`/runs/${run.data!.id}/cancel`, 'POST');
      notify('Cancellation requested…');
      await run.refetch();
    } catch (e) {
      notify((e as Error).message);
    }
  };
  useEffect(() => {
    const handler = (event: KeyboardEvent) => {
      if (useConfirmation.getState().pending || (event.target instanceof Element && event.target.closest('[role="dialog"]'))) return;
      const target = event.target instanceof Element ? event.target : null;
      const editing = target?.closest('input, textarea, select, [contenteditable]:not([contenteditable="false"])');
      const shortcut = (event.ctrlKey || event.metaKey) && !event.altKey ? event.key.toLowerCase() : '';
      if (shortcut === 's') {
        event.preventDefault();
        if (!running && !busy) void save();
        return;
      }
      if (event.defaultPrevented || editing || running || busy || page !== 'workflow' ||
          target?.closest('.inspector, .palette, .run-log')) return;
      if (shortcut === 'z') {
        event.preventDefault();
        if (event.shiftKey) state.redo();
        else state.undo();
      }
      if (shortcut === 'd') {
        event.preventDefault();
        state.duplicate();
      }
      if (shortcut === 'c' && state.selectedIds.length && window.getSelection()?.isCollapsed !== false) {
        event.preventDefault();
        state.copyNodes();
      }
      if (shortcut === 'v' && state.clipboard) {
        event.preventDefault();
        state.pasteNodes();
      }
      if (event.key === 'Delete' && state.selectedIds.length) {
        event.preventDefault();
        confirmComponentDeletion();
      }
    };
    window.addEventListener('keydown', handler);
    return () => window.removeEventListener('keydown', handler);
  });
  const openProject = async () => {
    const path = await pickProjectOpen();
    if (path) await switchProject(path);
  };
  const selectFailedNode = (nodeId: string) => {
    setPage('workflow');
    useWorkspace.getState().select(nodeId);
  };
  const initialError = catalog.error ?? workflow.error;
  if (initialError)
    return (
      <div className="startup">
        <h1>Workspace unavailable</h1>
        <p>{initialError.message}</p>
        <Button
          onClick={() => {
            catalog.refetch();
            workflow.refetch();
          }}
        >
          Try again
        </Button>
      </div>
    );
  if (!state.document || !catalog.data)
    return (
      <div className="startup">
        <LoaderCircle className="spin" />
        <p>Opening SimBridge…</p>
      </div>
    );
  const themeToggle = (
    <Button
      type="button"
      variant="ghost"
      size="icon"
      title={darkMode ? 'Switch to light mode' : 'Switch to dark mode'}
      aria-label={darkMode ? 'Switch to light mode' : 'Switch to dark mode'}
      disabled={saveTheme.isPending}
      onClick={() => saveTheme.mutate({ theme: darkMode ? 'light' : 'dark' }, { onError: error => notify(error.message) })}
    >
      {darkMode ? <SunMedium size={16} /> : <Moon size={16} />}
    </Button>
  );
  const stopRunButton = (
    running && (
      <Button
        variant="destructive"
        className="stop-button"
        disabled={busy}
        onClick={() => void cancel()}
      >
        <Square size={14} /> <span>Stop run</span>
      </Button>
    )
  );
  const runOutputToggle = (
      <Button
      variant={showLogs ? 'secondary' : 'ghost'}
      size="sm"
      aria-pressed={showLogs}
      onClick={() => setShowLogs(!showLogs)}
    >
      <PanelBottom size={15} />
      {showLogs ? 'Hide run output' : 'Run output'}
      {running && <span className="status-dot running" />}
    </Button>
  );

  return (
    <div className={`app ${darkMode ? 'dark' : 'light'}`}>
      <nav className="app-navigation" aria-label="Main navigation">
        <div className="app-brand">
          <img
            src={darkMode ? '/simbridge-logo-light.png' : '/simbridge-logo-dark.png'}
            alt="SimBridge"
          />
        </div>
        <div className="app-navigation-items">
          {(
            [
              { id: 'workflow', label: 'Workflow', icon: GitBranch },
              { id: 'data', label: 'Data', icon: Database },
              { id: 'settings', label: 'Settings', icon: SettingsIcon },
              { id: 'logs', label: 'Logs', icon: Terminal },
            ] as const
          ).map((item) => (
            <Button
              key={item.id}
              title={item.label}
              aria-current={page === item.id ? 'page' : undefined}
              variant={page === item.id ? 'secondary' : 'ghost'}
              className="app-navigation-item"
              onClick={() => { setPage(item.id); setVisited(pages => pages.includes(item.id) ? pages : [...pages, item.id]); }}
            >
              <item.icon size={16} />
              <span>{item.label}</span>
            </Button>
          ))}
        </div>
      </nav>
      <main>
        <header className={page === 'workflow' ? 'topbar workflow-topbar' : 'topbar'}>
          <div className="topbar-status">
            <Badge variant={state.dirty ? 'secondary' : 'outline'}>
              {state.dirty ? 'Unsaved' : 'Saved'}
            </Badge>
            {page === 'workflow' && (
              <div ref={setWorkflowControls} inert={busy} className="workflow-controls" role="group" aria-label="Workflow controls" />
            )}
          </div>
      <strong className="topbar-title" title={projectPath ?? state.document.name}>{projectName}</strong>
          <div className="button-row">
            <div className="project-menu">
              <DropdownMenu.Root>
                <DropdownMenu.Trigger asChild><Button variant="outline">File</Button></DropdownMenu.Trigger>
                <DropdownMenu.Portal>
                  <DropdownMenu.Content className="project-menu-content" sideOffset={5} align="start">
                    <DropdownMenu.Item disabled={running || busy} onSelect={() => void switchProject()}>New</DropdownMenu.Item>
                    <DropdownMenu.Item disabled={running || busy} onSelect={() => void openProject()}>Open</DropdownMenu.Item>
                    <DropdownMenu.Item disabled={running || busy} onSelect={() => void save(true)}>Save As</DropdownMenu.Item>
                    <DropdownMenu.Item disabled={!draft.available || running || busy} onSelect={() => void draft.prompt()}>
                      Recover unsaved changes
                    </DropdownMenu.Item>
                    <DropdownMenu.Separator />
                    <DropdownMenu.Sub>
                      <DropdownMenu.SubTrigger>Open Recent</DropdownMenu.SubTrigger>
                      <DropdownMenu.Portal>
                        <DropdownMenu.SubContent className="project-menu-content" sideOffset={5}>
                          {recent.data?.length ? recent.data.map(item => (
                            <DropdownMenu.Item key={item.path} disabled={running || busy} onSelect={() => void switchProject(item.path)}>
                              <div><strong>{item.name}</strong><br /><small>{item.folder}</small></div>
                            </DropdownMenu.Item>
                          )) : <DropdownMenu.Item disabled>No recent projects</DropdownMenu.Item>}
                        </DropdownMenu.SubContent>
                      </DropdownMenu.Portal>
                    </DropdownMenu.Sub>
                  </DropdownMenu.Content>
                </DropdownMenu.Portal>
              </DropdownMenu.Root>
            </div>
            {themeToggle}
            <Button disabled={running || busy} onClick={() => void save()}>
              <Save size={14} />
            {isJsonWorkflow ? 'Save as project' : busy ? 'Working…' : 'Save'}
            </Button>
            {stopRunButton}
            {page === 'workflow' && (
              <div ref={setCanvasSettings} inert={busy} className="workflow-controls" role="group" aria-label="Canvas settings" />
            )}
          </div>
        </header>
        {page === 'logs' && (
          <div className="workspace-toolbar">
            <span className="workspace-name">{page.charAt(0).toUpperCase() + page.slice(1)}</span>
            {runOutputToggle}
          </div>
        )}
        {message && (
          <div className="feedback" role="status">
            <span>{message}</span>
            <Button
              variant="ghost"
              size="icon"
              aria-label="Dismiss message"
              onClick={() => setMessage('')}
            >
              <X size={16} />
            </Button>
          </div>
        )}
        <div className="page-content">
          <div
            className="editor-container"
            style={{
              display: page === 'workflow' ? 'flex' : 'none',
              pointerEvents: busy ? 'none' : undefined,
            }}
          >
            <Editor
              layout={layout}
              onPanelWidth={(panel, width) => changeLayout(current => ({
                ...current, [panel]: typeof width === 'function' ? width(current[panel]) : width,
              }))}
              active={page === 'workflow'}
              catalog={catalog.data}
              run={run.data}
              startSchedule={startSchedule.data}
              onRun={start}
              onSaveConnector={saveConnector}
              onRetryNode={(nodeId) => saveRetryNode(nodeId, true)}
              saving={busy}
              onStop={cancel}
              notify={notify}
              workflowControls={workflowControls}
              canvasSettings={canvasSettings}
              toolbarActions={(
                <>
                  <Button
                    variant="ghost"
                    size="icon"
                    aria-label="Undo (Ctrl+Z)"
                    title="Undo (Ctrl+Z)"
                    disabled={running || busy || !state.past.length}
                    onClick={state.undo}
                  >
                    <Undo2 size={16} />
                  </Button>
                  <Button
                    variant="ghost"
                    size="icon"
                    aria-label="Redo (Ctrl+Shift+Z)"
                    title="Redo (Ctrl+Shift+Z)"
                    disabled={running || busy || !state.future.length}
                    onClick={state.redo}
                  >
                    <Redo2 size={16} />
                  </Button>
                  {state.selectedIds.length > 1 && <Button
                    variant="ghost"
                    size="sm"
                    title="Delete selected nodes (Delete)"
                    disabled={running || busy}
                    onClick={confirmComponentDeletion}
                  >
                    <Trash2 size={16} /> Delete {state.selectedIds.length} nodes
                  </Button>}
                </>
              )}
              runOutputToggle={runOutputToggle}
            />
          </div>
          {visited.includes('data') && <div hidden={page !== 'data'} className="retained-page"><DataExplorer key={JSON.stringify([projectPath, dataLocation.data?.path])} folder={dataLocation.data?.path} saved={Boolean(projectPath)} /></div>}
          {page === 'logs' && <RunLog run={run.data} onSelectNode={selectFailedNode} onHistorySettings={openHistorySettings} />}
          {visited.includes('settings') && <div hidden={page !== 'settings'} className="retained-page"><Settings section={settingsSection} setSection={setSettingsSection} reviewMode={trust.data?.state === 'review' || trust.data?.state === 'pending'} onTrust={() => void changeTrust(true)} onResetLayout={() => {
            changeLayout(() => defaultLayout);
            window.chrome?.webview?.postMessage({ type: 'resetWindowLayout' });
          }} /></div>}
        </div>
        {showLogs && page !== 'logs' && <RunLog run={run.data} compact onSelectNode={selectFailedNode} />}
        <footer className="statusbar">
          {(run.error || waitingForRetry || running || run.data?.status === 'failed' || run.data?.status === 'completed') && <span>
            <i className={'status-dot ' + (running ? 'running' : 'completed')} />
            {run.error ? 'Runtime disconnected' : waitingForRetry ? 'Waiting for retry' : running ? 'Running' : run.data?.status === 'failed' ? 'Failed' : 'Completed'}
          </span>}
          <span style={{ marginInlineStart: 'auto' }}>
            Revision {state.document.revision} · {state.document.graph.nodes.length} nodes
            <span className="statusbar-divider">|</span>SimBridge
          </span>
        </footer>
      </main>
      <ConfirmDialog />
    </div>
  );
}
