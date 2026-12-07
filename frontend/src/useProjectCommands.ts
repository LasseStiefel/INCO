import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api, ApiError, pickProjectSave } from './api';
import { chooseProjectAction } from './ConfirmDialog';
import { useWorkspace } from './store';
import type { Component, Diagnostic, Run, Workflow } from './types';

type Project = { path: string | null; isJsonWorkflow: boolean };
type SaveResult = { document: Workflow; diagnostics: Diagnostic[] };
type SaveOutcome = 'saved' | 'cancelled' | 'failed';
type ProjectSaveResult = SaveResult & { projectPath: string; requiredSystemVariables: string[]; availableSystemVariables: string[] };
const projectQueries = ['workspace', 'python-environment', 'python-requirements', 'files', 'table-files',
  'file', 'connector-json-files', 'connector-preview', 'connector-settings', 'resolved-file-path'];

type OpenResult = { document: Workflow; isJsonWorkflow: boolean; missingSystemVariables: string[] };

export function useProjectCommands({ running, setBusy, notify }: {
  running: boolean;
  setBusy: (busy: boolean) => void;
  notify: (message: string) => void;
}) {
  const client = useQueryClient();
  const project = useQuery({ queryKey: ['project'], queryFn: ({ signal }) => api<Project>('/project', 'GET', undefined, signal) });
  const projectPath = project.data?.path ?? null;
  const isJsonWorkflow = project.data?.isJsonWorkflow ?? false;

  async function load(document: Workflow, activeProject?: Project) {
    await client.cancelQueries({ queryKey: ['workflow'] });
    if (activeProject) {
      await client.cancelQueries({ queryKey: ['project'] });
      client.setQueryData(['project'], activeProject);
      useWorkspace.getState().select(null);
    }
    useWorkspace.getState().load(document);
    client.setQueryData(['workflow'], document);
    void client.invalidateQueries({ queryKey: ['project-variables'] });
    void client.invalidateQueries({ queryKey: ['system-variables'] });
    if (activeProject) await Promise.all(['recent-projects', ...projectQueries].map(key => client.invalidateQueries({ queryKey: [key] })));
  }

  async function persist(document = useWorkspace.getState().document!) {
    const result = await api<SaveResult>('/workflow', 'PUT', document);
    await load(result.document);
    return result;
  }

  const saveRetryNode = async (nodeId: string, resume: boolean, connectorDraft?: Component) => {
    const currentRun = client.getQueryData<Run | null>(['run']);
    const retry = currentRun?.nodeRetries?.find(item => item.nodeId === nodeId);
    if (!currentRun || !retry) throw new Error('This node is no longer waiting for retry.');
    const document = useWorkspace.getState().document!;
    const node = document.graph.nodes.find(item => item.id === nodeId)!;
    const component = connectorDraft ?? document.components.find(item => item.id === node.connectorId)!;
    const path = `/runs/${currentRun.id}/node-retries/${retry.id}/settings`;
    setBusy(true);
    try {
      const result = await api<{ document: Workflow }>(path, 'PUT', {
        revision: document.revision, component, actions: node.actions, resume,
      });
      const saved = result.document;
      const draft = structuredClone(useWorkspace.getState().document!);
      draft.revision = saved.revision;
      const index = draft.components.findIndex(item => item.id === component.id);
      draft.components[index] = saved.components.find(item => item.id === component.id)!;
      draft.graph.nodes.find(item => item.id === nodeId)!.actions =
        saved.graph.nodes.find(item => item.id === nodeId)!.actions;
      if (JSON.stringify(draft) === JSON.stringify(saved)) useWorkspace.getState().load(saved);
      else useWorkspace.setState({ document: draft, dirty: true, past: [], future: [] });
      client.setQueryData(['workflow'], saved);
    } finally {
      setBusy(false);
    }
  };
  const saveConnector = async (component: Component) => {
    if (running) {
      const node = useWorkspace.getState().document?.graph.nodes.find(item => item.connectorId === component.id);
      if (!node) throw new Error('The connector is no longer in this workflow.');
      await saveRetryNode(node.id, false, component);
      return;
    }
    const document = structuredClone(useWorkspace.getState().document!);
    const target = document.components.find(item => item.id === component.id);
    if (!target) throw new Error('The connector is no longer in this workflow.');
    target.settings = component.settings;
    target.pipeline = component.pipeline;
    setBusy(true);
    try { await persist(document); }
    finally { setBusy(false); }
  };
  async function save(asNewFile = false): Promise<SaveOutcome> {
    setBusy(true);
    try {
      const current = client.getQueryData<Project>(['project']);
      const path = asNewFile || current?.isJsonWorkflow || !current?.path ? await pickProjectSave() : current.path;
      if (!path) return 'cancelled';
      const document = useWorkspace.getState().document!;
      const write = (destination: string, separateCopy = false) =>
        api<ProjectSaveResult>('/project', 'PUT', { path: destination, document, separateCopy });
      try {
        const result = await write(path);
        await load(result.document, { path: result.projectPath, isJsonWorkflow: false });
        const missing = (result.requiredSystemVariables ?? []).filter(name => !(result.availableSystemVariables ?? []).includes(name));
        notify([
          result.diagnostics.length ? 'Draft saved.' : 'Workflow saved and ready to run.',
          ...result.diagnostics.map(item => item.message),
          missing.length ? 'Set up these system variables in Settings: ' + missing.join(', ') + '.' : '',
        ].filter(Boolean).join(' '));
        return 'saved';
      } catch (error) {
        if (!(error instanceof ApiError) || error.status !== 409) throw error;
        const choice = await chooseProjectAction({
          title: 'The project changed since you opened it',
          message: 'Keep your edits as a separate project, or discard them and reload the latest revision.',
          confirmLabel: 'Save a separate copy',
          alternativeLabel: 'Discard edits and reload',
        });
        if (choice === 'alternative') {
          await load(await api<Workflow>('/workflow'));
          notify('Latest revision loaded.');
        } else if (choice === 'confirm') {
          const destination = await pickProjectSave();
          if (destination) {
            await write(destination, true);
            notify('Separate copy saved. Your edits are still open.');
          }
        }
        return 'cancelled';
      }
    } catch (error) {
      notify((error as Error).message);
      return 'failed';
    } finally { setBusy(false); }
  }

  async function switchProject(path?: string, example = false) {
    if (running) { notify('Stop the active workflow before changing projects.'); return false; }
    if (useWorkspace.getState().dirty) {
      const choice = await chooseProjectAction({
        title: 'Unsaved project changes',
        message: 'Save your changes before switching projects?',
        confirmLabel: 'Save and continue',
        alternativeLabel: 'Discard and continue',
      });
      if (choice === 'cancel' || (choice === 'confirm' && await save() !== 'saved')) return false;
    }
    setBusy(true);
    try {
      if (path) {
        const opened = await api<OpenResult>('/project/open', 'POST', { path });
        await load(opened.document, { path, isJsonWorkflow: opened.isJsonWorkflow });
        notify(opened.missingSystemVariables.length
          ? 'Set up these system variables in Settings: ' + opened.missingSystemVariables.join(', ') + '.'
          : 'Project opened.');
      } else {
        const blank = await api<Workflow>(example ? '/project/example' : '/project/new', 'POST');
        await load(blank, { path: null, isJsonWorkflow: false });
        notify(example ? 'Example loaded. Select Start flow on the Start node, then open Data to inspect the output.' : 'New project. Save to choose its file.');
      }
      await client.invalidateQueries({ queryKey: ['project-trust'] });
      await client.cancelQueries({ queryKey: ['run'] });
      client.setQueryData(['run'], null);
      return true;
    } catch (error) { notify((error as Error).message); return false; }
    finally { setBusy(false); }
  }

  return { projectPath, projectReady: project.isSuccess, isJsonWorkflow, persist, save, saveConnector, saveRetryNode, switchProject };
}
