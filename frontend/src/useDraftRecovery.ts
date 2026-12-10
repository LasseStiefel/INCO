import { useEffect, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from './api';
import { chooseProjectAction } from './ConfirmDialog';
import { useWorkspace } from './store';
import type { Workflow } from './types';

type Draft = { id: string; path: string | null; document: Workflow; savedAt: string };

export function useDraftRecovery({ document, dirty, projectPath, ready, running, switchProject, notify }: {
  document: Workflow | null;
  dirty: boolean;
  projectPath: string | null;
  ready: boolean;
  running: boolean;
  switchProject: (path?: string) => Promise<boolean>;
  notify: (message: string) => void;
}) {
  const [id] = useState(() => crypto.randomUUID());
  const client = useQueryClient();
  const recovery = useQuery({
    queryKey: ['recoverable-draft', id],
    queryFn: () => api<Draft | null>('/project/draft?exclude=' + id),
    staleTime: Infinity,
  });
  const queued = useRef(Promise.resolve());
  const written = useRef(false);
  const timer = useRef<number | undefined>(undefined);
  const recoveredId = useRef<string | null>(null);
  const offered = useRef(false);

  const clearDraft = (draftId: string) => api('/project/draft/' + draftId, 'DELETE').then(() => {});
  const discard = async () => {
    window.clearTimeout(timer.current);
    await queued.current;
    if (written.current) await clearDraft(id);
    if (recoveredId.current) await clearDraft(recoveredId.current);
    if (recoveredId.current) client.setQueryData(['recoverable-draft', id], null);
    written.current = false;
    recoveredId.current = null;
  };

  useEffect(() => {
    if (!ready) return;
    if (!document || !dirty) {
      if (written.current || recoveredId.current)
        void discard().catch(error => notify(error.message));
      return;
    }
    timer.current = window.setTimeout(() => {
      written.current = true;
      queued.current = queued.current.then(async () => {
        await api('/project/draft/' + id, 'PUT', { path: projectPath, document });
      }).catch(error => notify('Could not save draft recovery. ' + error.message));
    }, 350);
    return () => window.clearTimeout(timer.current);
  }, [document, dirty, id, projectPath, ready, notify]);

  const restore = async () => {
    const draft = recovery.data;
    if (!draft || !ready || running) return;
    if (useWorkspace.getState().dirty) { notify('Save or discard your current changes before recovering a draft.'); return; }
    if (draft.path !== projectPath && !await switchProject(draft.path ?? undefined)) return;
    recoveredId.current = draft.id;
    useWorkspace.setState({ document: draft.document, dirty: true, selected: null, selectedIds: [], clipboard: null, past: [], future: [] });
    notify('Unsaved draft recovered. Save when you are ready to update the project.');
  };

  const prompt = async () => {
    const draft = recovery.data;
    if (!draft) return;
    const choice = await chooseProjectAction({
      title: 'Recover unsaved changes',
      message: `${draft.path?.split(/[\\/]/).pop() ?? draft.document.name ?? 'Untitled workflow'} · ${new Date(draft.savedAt).toLocaleString()}`,
      confirmLabel: 'Recover draft',
    });
    if (choice === 'confirm') await restore();
  };

  useEffect(() => {
    if (!ready || !document || dirty || running || !recovery.data || offered.current) return;
    offered.current = true;
    void prompt();
  }, [ready, document, dirty, running, recovery.data]);

  return { available: ready && Boolean(recovery.data), prompt, discard };
}
