import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import {
  Table,
  TableHeader,
  TableBody,
  TableRow,
  TableHead,
  TableCell,
} from '@/components/ui/table';
import { Alert, AlertDescription } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Card } from '@/components/ui/card';
import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Copy, FileJson, Pencil, RefreshCw, Search, Trash2 } from './icons';
import { api } from './api';
import { useConfirmation } from './ConfirmDialog';
import type { Artifact, DataContent, Run } from './types';

function ErrorMessage({ error }: { error: Error | null }) {
  return error ? (
    <Alert variant="destructive">
      <AlertDescription>{error.message}</AlertDescription>
    </Alert>
  ) : null;
}
export function TablePreview({
  content,
  onEditRow,
  rowOffset = 0,
  label = 'File table',
}: {
  content?: DataContent;
  onEditRow?: (index: number, row: Record<string, unknown>) => void;
  rowOffset?: number;
  label?: string;
}) {
  const [raw, setRaw] = useState(false);
  if (!content) return <p className="muted">Loading data…</p>;
  if (content.missing)
    return (
      <div className="empty-state">
        No result file yet. Run a configured workflow to produce data.
      </div>
    );
  if (content.table === null)
    return (
      <div className="grid gap-3 px-5 py-4">
        <p className="text-sm text-muted-foreground">Table view requires a valid table JSON file.</p>
        <pre className="json-view">{content.raw}</pre>
      </div>
    );
  const keys = Object.keys(content.table[0] ?? {});
  return (
    <>
      <div className="table-toolbar">
        <span>
          {content.total.toLocaleString()} {content.total === 1 ? 'row' : 'rows'}{' '}
          {content.modified && `· ${new Date(content.modified).toLocaleString()}`}
        </span>
        <Button variant="outline" size="sm" onClick={() => setRaw(!raw)}>
          {raw ? 'Table view' : 'View JSON'}
        </Button>
      </div>
      {raw ? (
        <pre className="json-view">{content.raw}</pre>
      ) : content.table.length ? (
        <div className="table-scroll">
          <Table aria-label={label}>
            <TableHeader>
              <TableRow>
                <TableHead scope="col">#</TableHead>
                {keys.map((k) => (
                  <TableHead key={k} scope="col">
                    {k}
                  </TableHead>
                ))}
                {onEditRow && <TableHead scope="col">Actions</TableHead>}
              </TableRow>
            </TableHeader>
            <TableBody>
              {content.table.map((row, index) => (
                <TableRow key={index}>
                  <TableCell className="muted">{rowOffset + index + 1}</TableCell>
                  {keys.map((k) => (
                    <TableCell key={k}>
                      {row[k] === null ? 'null' : String(row[k] ?? '')}
                    </TableCell>
                  ))}
                  {onEditRow && (
                    <TableCell>
                      <Button
                        variant="ghost"
                        size="sm"
                        onClick={() => onEditRow(rowOffset + index, row)}
                      >
                        Edit row
                      </Button>
                    </TableCell>
                  )}
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </div>
      ) : (
        <div className="empty-state">This table is empty.</div>
      )}
    </>
  );
}
export function DataExplorer({ folder, saved }: { folder?: string; saved: boolean }) {
  const client = useQueryClient();
  const confirm = useConfirmation((state) => state.open);
  const files = useQuery({ queryKey: ['files'], queryFn: () => api<Artifact[]>('/data') });
  const editableFiles = useQuery({
    queryKey: ['table-files'],
    queryFn: () => api<string[]>('/data/table-files'),
  });
  const [name, setName] = useState('');
  const [offset, setOffset] = useState(0);
  const [search, setSearch] = useState('');
  const [operation, setOperation] = useState<'rename' | 'duplicate' | null>(null);
  const [newName, setNewName] = useState('');
  const [editRow, setEditRow] = useState<number | null>(null);
  const [editJson, setEditJson] = useState('');
  const [editRevision, setEditRevision] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [actionError, setActionError] = useState<Error | null>(null);
  const content = useQuery({
    queryKey: ['file', name, offset],
    queryFn: () =>
      api<DataContent>(`/data/content?name=${encodeURIComponent(name)}&offset=${offset}&limit=100`),
    enabled: !!name,
  });
  const filteredFiles = files.data?.filter(file => file.name.toLowerCase().includes(search.toLowerCase()));
  const editable = editableFiles.data?.includes(name) ?? false;
  const refresh = async () => {
    await Promise.all([
      client.invalidateQueries({ queryKey: ['files'] }),
      client.invalidateQueries({ queryKey: ['table-files'] }),
      client.invalidateQueries({ queryKey: ['file'] }),
    ]);
  };
  const move = async () => {
    if (!operation) return;
    setBusy(true);
    setActionError(null);
    try {
      const result = await api<{ name: string }>(`/data/${operation}`, 'POST', { name, newName });
      setName(result.name);
      setOffset(0);
      setOperation(null);
      setNewName('');
      setEditRow(null);
      await refresh();
    } catch (error) {
      setActionError(error instanceof Error ? error : new Error(String(error)));
    } finally {
      setBusy(false);
    }
  };
  const remove = () =>
    confirm({
      title: `Delete “${name}”?`,
      message:
        'This permanently deletes the file from the project folder. Workflow components that use this path will need to be updated.',
      confirmLabel: 'Delete file',
      onConfirm: () => {
        void (async () => {
          setBusy(true);
          setActionError(null);
          try {
            await api(`/data/file?name=${encodeURIComponent(name)}`, 'DELETE');
            setName('');
            setOffset(0);
            setEditRow(null);
            await refresh();
          } catch (error) {
            setActionError(error instanceof Error ? error : new Error(String(error)));
          } finally {
            setBusy(false);
          }
        })();
      },
    });
  const saveRow = async () => {
    if (editRow === null || !editRevision) return;
    let row: Record<string, unknown>;
    try {
      const parsed: unknown = JSON.parse(editJson);
      if (!parsed || Array.isArray(parsed) || typeof parsed !== 'object')
        throw new Error('A row must be a JSON object.');
      row = parsed as Record<string, unknown>;
    } catch (error) {
      setActionError(error instanceof Error ? error : new Error(String(error)));
      return;
    }
    setBusy(true);
    setActionError(null);
    try {
      await api('/data/row', 'PUT', {
        name,
        index: editRow,
        modifiedTicks: editRevision,
        row,
      });
      setEditRow(null);
      await refresh();
    } catch (error) {
      setActionError(error instanceof Error ? error : new Error(String(error)));
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="page">
      <div className="page-title shell-page-heading">
        <div>
          <h1>Data explorer</h1>
          <p>{saved ? 'Inspect JSON files and edit tables in the project folder and its subfolders.' : 'Showing JSON files in the workspace until you save or open a project.'}{folder && <> <code>{folder}</code></>}</p>
        </div>
        <Button
          variant="outline"
          onClick={() => {
            void refresh();
          }}
        >
          <RefreshCw size={14} /> Refresh
        </Button>
      </div>
      <ErrorMessage error={files.error} />
      <ErrorMessage error={actionError} />
      <div className="data-layout">
        <Card className="workspace-card file-list">
          <label className="data-search">
            <Search size={15} />
            <Input
              aria-label="Search files"
              value={search}
              onChange={(event) => setSearch(event.target.value)}
              placeholder="Search files"
            />
          </label>
          <div className="data-file-count">{files.data?.length ?? 0} JSON files</div>
          {files.data?.length === 0 && <p className="muted">No JSON files here yet. Run a workflow with a Save Data node to create one.</p>}
          {!!files.data?.length && filteredFiles?.length === 0 && (
            <div className="file-search-empty">
              <p>No files match “{search}”.</p>
              <Button variant="outline" onClick={() => setSearch('')}>Clear search</Button>
            </div>
          )}
          {filteredFiles?.map((file) => (
              <Button
                key={file.name}
                variant={name === file.name ? 'secondary' : 'ghost'}
                aria-pressed={name === file.name}
                onClick={() => {
                  setName(file.name);
                  setOffset(0);
                  setOperation(null);
                  setEditRow(null);
                  setActionError(null);
                }}
              >
                <FileJson size={19} />
                <span>
                  <strong>{file.name}</strong>
                  <small>
                    {(file.length / 1024).toFixed(1)} KB ·{' '}
                    {new Date(file.modified).toLocaleDateString()}
                  </small>
                </span>
              </Button>
            ))}
        </Card>
        <Card className="workspace-card file-preview">
          {name ? (
            <>
              <div className="data-preview-head">
                <h2>{name}</h2>
                {editable && (
                  <div className="data-actions">
                    <Button
                      variant="outline"
                      size="sm"
                      disabled={busy}
                      onClick={() => {
                        setOperation('rename');
                        setNewName(name);
                        setEditRow(null);
                      }}
                    >
                      <Pencil size={14} /> Rename
                    </Button>
                    <Button
                      variant="outline"
                      size="sm"
                      disabled={busy}
                      onClick={() => {
                        setOperation('duplicate');
                        setNewName(name.replace(/\.json$/i, '-copy.json'));
                        setEditRow(null);
                      }}
                    >
                      <Copy size={14} /> Duplicate
                    </Button>
                    <Button variant="destructive" size="sm" disabled={busy} onClick={remove}>
                      <Trash2 size={14} /> Delete
                    </Button>
                  </div>
                )}
              </div>
              {!editable && !editableFiles.isLoading && content.data?.table && (
                <p className="data-readonly">
                  You can edit valid table JSON files up to 8 MB here.
                </p>
              )}
              {operation && (
                <div className="data-action-panel">
                  <label>
                    <span>{operation === 'rename' ? 'New file name' : 'Duplicate as'}</span>
                    <Input value={newName} onChange={(event) => setNewName(event.target.value)} />
                  </label>
                  <p>
                    Use a unique .json path inside the project folder. Renaming a file does not update
                    workflow references.
                  </p>
                  <div>
                    <Button disabled={busy || !newName.trim()} onClick={() => void move()}>
                      {operation === 'rename' ? 'Rename file' : 'Create copy'}
                    </Button>
                    <Button variant="outline" onClick={() => setOperation(null)}>
                      Cancel
                    </Button>
                  </div>
                </div>
              )}
              <ErrorMessage error={content.error} />
              {!content.error && (
                <TablePreview
                  key={name}
                  content={content.data}
                  rowOffset={offset}
                  onEditRow={
                    editable
                      ? (index, row) => {
                          setEditRow(index);
                          setEditRevision(content.data?.modifiedTicks);
                          setEditJson(JSON.stringify(row, null, 2));
                          setOperation(null);
                          setActionError(null);
                        }
                      : undefined
                  }
                />
              )}
              {editRow !== null && (
                <div className="data-action-panel data-row-editor">
                  <label>
                    <span>Edit row {editRow + 1}</span>
                    <Textarea
                      value={editJson}
                      onChange={(event) => setEditJson(event.target.value)}
                      spellCheck={false}
                      rows={10}
                    />
                  </label>
                  <p>
                    Keep the column names and use values that match the table’s column types.
                  </p>
                  <div>
                    <Button disabled={busy} onClick={() => void saveRow()}>
                      Save row
                    </Button>
                    <Button variant="outline" onClick={() => setEditRow(null)}>
                      Cancel
                    </Button>
                  </div>
                </div>
              )}
              {!!content.data?.total && <div className="table-toolbar">
                <Button
                  variant="outline"
                  size="sm"
                  disabled={offset === 0}
                  onClick={() => setOffset(Math.max(0, offset - 100))}
                >
                  Previous
                </Button>
                <span>
                  Rows {offset + 1}–{Math.min(offset + 100, content.data.total)} of {content.data.total}
                </span>
                <Button
                  variant="outline"
                  size="sm"
                  disabled={offset + 100 >= (content.data?.total ?? 0)}
                  onClick={() => setOffset(offset + 100)}
                >
                  Next
                </Button>
              </div>}
            </>
          ) : (
            !!filteredFiles?.length && <div className="empty-state">Select a file to inspect its contents.</div>
          )}
        </Card>
      </div>
    </div>
  );
}
type HistoryEntry = {
  id: string;
  workflowName: string;
  revision: number;
  status: string;
  trigger: string;
  triggerNode?: string;
  startedAt: string;
  finishedAt: string;
  failedNode?: string;
  error?: string;
  recordPreviews?: Run['nodeData'];
};

function RunHistory({ onSettings }: { onSettings?: () => void }) {
  const history = useQuery({
    queryKey: ['run-history'],
    queryFn: () => api<{ entries: HistoryEntry[]; keepRecordPreviews: boolean }>('/runs/history'),
  });
  return (
    <section className="run-history" aria-labelledby="run-history-title">
      <h3 id="run-history-title">Run history</h3>
      {onSettings && <div className="button-row"><Button variant="outline" size="sm" onClick={onSettings}>Run history settings</Button></div>}
      <ErrorMessage error={history.error} />
      {history.data?.entries.length ? history.data.entries.map(entry => (
        <details key={entry.id}>
          <summary>
            <strong>{entry.workflowName}</strong> · {entry.status} · {new Date(entry.startedAt).toLocaleString()}
          </summary>
          <p>Revision {entry.revision} · {entry.trigger === 'scheduled' ? 'Scheduled' : 'Manual'}
            {entry.triggerNode && ' · ' + entry.triggerNode}
            {' · '}{((Date.parse(entry.finishedAt) - Date.parse(entry.startedAt)) / 1000).toFixed(1)}s
          </p>
          {entry.error && <p className="run-history-error">{entry.failedNode && <strong>{entry.failedNode} · </strong>}{entry.error}</p>}
          {Object.entries(entry.recordPreviews ?? {}).map(([nodeId, preview]) => (
            <details key={nodeId}>
              <summary>{nodeId} · {preview.rowCount} rows{preview.previewTruncated && ' · Preview truncated'}</summary>
              <pre className="json-view">{preview.preview}</pre>
            </details>
          ))}
        </details>
      )) : !history.isPending && !history.isError && <p className="muted">No completed runs yet.</p>}
    </section>
  );
}

export function RunLog({ run, compact = false, onSelectNode, onHistorySettings }: { run?: Run | null; compact?: boolean; onSelectNode?: (id: string) => void; onHistorySettings?: () => void }) {
  const [resumeError, setResumeError] = useState<Error | null>(null);
  const [resuming, setResuming] = useState<string | null>(null);
  const client = useQueryClient();
  const resume = async (id: string) => {
    if (!run) return;
    setResuming(id);
    setResumeError(null);
    try {
      await api(`/runs/${run.id}/breakpoints/${id}/resume`, 'POST');
      await client.invalidateQueries({ queryKey: ['run'] });
    } catch (error) {
      setResumeError(error instanceof Error ? error : new Error(String(error)));
    } finally {
      setResuming(null);
    }
  };
  const logs = useQuery({
    queryKey: ['logs'],
    queryFn: () => api<string[]>('/logs'),
    refetchInterval: 1500,
    enabled: !compact,
  });
  return (
    <div className={compact ? 'run-log' : 'page'}>
      {!compact && (
        <div className="page-title shell-page-heading">
          <div>
            <h1>Run inspector</h1>
            <p>Latest run events and application logs for this session.</p>
          </div>
        </div>
      )}
      <div className="log-heading">
        <strong>{run ? 'Run output' : 'No runs yet'}</strong>
        {run && (
          <>
            <Badge
              className={'badge ' + run.status}
              variant={run.status === 'failed' ? 'destructive' : 'secondary'}
            >
              {run.status}
            </Badge>
            {!!run.nodeRetries?.length && <span className="muted">Waiting for retry</span>}
            <details className="run-details"><summary>Run details</summary>
              <span>Run {run.id.slice(0, 8)} · Revision {run.revision} · {new Date(run.startedAt).toLocaleTimeString()}
              {run.finishedAt &&
                ` · ${((Date.parse(run.finishedAt) - Date.parse(run.startedAt)) / 1000).toFixed(1)}s`}</span>
            </details>
          </>
        )}
      </div>
      <div className="log-entries">
        <ErrorMessage error={resumeError} />
        {run?.status === 'running' &&
          run.breakpoints?.map((breakpoint) => (
            <div className="log-line" key={breakpoint.id}>
              <span>Waiting at {breakpoint.name}</span>
              <Button disabled={resuming !== null} onClick={() => void resume(breakpoint.id)}>
                Resume {breakpoint.name}
              </Button>
            </div>
          ))}
        {run?.events.map((event) => (
          <div
            className={`log-line ${event.action === 'debug_print' && event.status === 'completed' ? 'debug-data-line' : ''}`}
            key={event.sequence}
          >
            <time>{new Date(event.timestamp).toLocaleTimeString()}</time>
            <span className={'log-status ' + event.status}>{event.status}</span>
            {event.action === 'debug_print' && event.status === 'completed' ? (
              <pre className="debug-data-view">{event.message}</pre>
            ) : (
              event.status === 'failed' && event.nodeId && onSelectNode
                ? <button className="run-error-link" onClick={() => onSelectNode(event.nodeId!)}>{event.message}</button>
                : <span>{event.message}</span>
            )}
          </div>
        ))}
        {!run?.events.length && (
          <p className="muted">Run a workflow to see action progress and results here.</p>
        )}
      </div>
      {!compact && (
        <>
          <RunHistory onSettings={onHistorySettings} />
          <h3>Application logs</h3>
          <ErrorMessage error={logs.error} />
          <pre className="json-view">{logs.data?.join('\n') || 'No application messages yet.'}</pre>
        </>
      )}
    </div>
  );
}
