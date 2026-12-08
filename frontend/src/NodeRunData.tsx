import { useEffect, useMemo, useState } from 'react';
import { Button } from '@/components/ui/button';
import {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from '@/components/ui/dialog';
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { Eye } from './icons';
import { TablePreview } from './Pages';
import type { RunEvent } from './types';

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function download(name: string, extension: string, content: string, type: string) {
  const stem = name
    .replace(/[^\p{L}\p{N}._-]+/gu, '-')
    .replace(/^[.-]+|[.-]+$/g, '')
    .slice(0, 120);
  const url = URL.createObjectURL(new Blob([content], { type }));
  const link = document.createElement('a');
  link.href = url;
  link.download = `${stem || 'workflow-data'}.${extension}`;
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

function recordsToCsv(records: Record<string, unknown>[]) {
  const columns = [...new Set(records.flatMap((record) => Object.keys(record)))];
  const cell = (value: unknown) => {
    let text =
      value == null ? '' : typeof value === 'object' ? JSON.stringify(value) : String(value);
    // Spreadsheet applications may evaluate string cells beginning with formula operators.
    if (typeof value === 'string' && /^(?:\s*[=+\-@]|[\t\r\n])/.test(text)) text = "'" + text;
    return '"' + text.replaceAll('"', '""') + '"';
  };
  return (
    [
      columns.map(cell),
      ...records.map((record) =>
        columns.map((column) => cell(Object.hasOwn(record, column) ? record[column] : undefined)),
      ),
    ]
      .map((row) => row.join(','))
      .join('\r\n') + '\r\n'
  );
}

type DataSnapshot = {
  name: string;
  data: NonNullable<RunEvent['data']>;
  sourceLabels: string[];
};

const windowQuery = '?view=workflow-data';
const readyMessage = 'simbridge:workflow-data-ready';
const snapshotMessage = 'simbridge:workflow-data-snapshot';

export function isWorkflowDataWindow() {
  return location.search === windowQuery;
}

function openWorkflowData(snapshot: DataSnapshot) {
  const popup = window.open('/' + windowQuery, '_blank', 'popup,width=960,height=720');
  if (!popup) return false;
  const origin = location.origin;
  const dark = document.documentElement.classList.contains('dark');
  const receive = (event: MessageEvent) => {
    if (event.origin !== origin || event.source !== popup || event.data !== readyMessage) return;
    popup.postMessage({ type: snapshotMessage, snapshot, dark }, origin);
    cleanup();
  };
  const cleanup = () => {
    window.removeEventListener('message', receive);
    window.clearTimeout(timeout);
  };
  const timeout = window.setTimeout(cleanup, 15_000);
  window.addEventListener('message', receive);
  return true;
}

export function WorkflowDataWindow() {
  const [snapshot, setSnapshot] = useState<DataSnapshot>();
  const [unavailable, setUnavailable] = useState(false);
  useEffect(() => {
    const opener: Window | null = window.opener;
    if (!opener || opener.closed) {
      setUnavailable(true);
      return;
    }
    const origin = location.origin;
    const receive = (event: MessageEvent) => {
      if (
        event.origin !== origin ||
        event.source !== opener ||
        event.data?.type !== snapshotMessage
      )
        return;
      clearTimeout(timeout);
      document.documentElement.classList.toggle('dark', event.data.dark === true);
      document.title = `Workflow data · ${event.data.snapshot.name}`;
      setSnapshot(event.data.snapshot);
      window.removeEventListener('message', receive);
    };
    const timeout = setTimeout(() => setUnavailable(true), 12_000);
    window.addEventListener('message', receive);
    opener.postMessage(readyMessage, origin);
    return () => {
      clearTimeout(timeout);
      window.removeEventListener('message', receive);
    };
  }, []);
  return (
    <main className="mx-auto grid max-w-5xl gap-4 p-4 sm:p-6">
      {snapshot ? (
        <WorkflowDataContent {...snapshot} onClose={() => window.close()} />
      ) : (
        <>
          <h1 className="text-xl font-semibold">Workflow data</h1>
          <p role="status" className="text-sm text-muted-foreground">
            {unavailable
              ? 'Open View data from a node in the workflow to load its cached records.'
              : 'Loading cached data…'}
          </p>
        </>
      )}
    </main>
  );
}

export function NodeRunData(snapshot: DataSnapshot) {
  const [fallbackOpen, setFallbackOpen] = useState(false);
  return (
    <Dialog open={fallbackOpen} onOpenChange={setFallbackOpen}>
      <DialogTrigger asChild>
        <Button
          type="button"
          variant="ghost"
          size="sm"
          className="nodrag"
          aria-label="View data"
          title="Open workflow data in a new window"
          onClick={(event) => {
            event.preventDefault();
            event.stopPropagation();
            if (!openWorkflowData(snapshot)) setFallbackOpen(true);
          }}
        >
          <Eye size={14} /> View data
        </Button>
      </DialogTrigger>
      <DialogContent
        className="max-h-[calc(100dvh-2rem)] min-w-0 overflow-auto sm:max-w-3xl"
        onClick={(event) => event.stopPropagation()}
        showCloseButton={false}
      >
        <WorkflowDataContent {...snapshot} inDialog />
      </DialogContent>
    </Dialog>
  );
}

function WorkflowDataContent({
  name,
  data,
  sourceLabels,
  inDialog,
  onClose,
}: DataSnapshot & {
  inDialog?: boolean;
  onClose?: () => void;
}) {
  const [source, setSource] = useState('');
  const payload = useMemo<unknown>(() => {
    if (data.previewTruncated) return undefined;
    try {
      return JSON.parse(data.preview);
    } catch {
      return undefined;
    }
  }, [data.preview, data.previewTruncated]);

  const multipleSources = data.sources.length > 1 && isObject(payload);
  const selectedSource = data.sources.includes(source) ? source : data.sources[0];
  const selected = multipleSources && isObject(payload) ? payload[selectedSource] : payload;
  const value = isObject(selected) ? selected.table : undefined;
  const rows = Array.isArray(value) ? value.filter(isObject) : [];
  const raw = selected === undefined ? data.preview : JSON.stringify(selected, null, 2);
  const sourceName = multipleSources
    ? (sourceLabels[data.sources.indexOf(selectedSource)] ?? selectedSource)
    : undefined;
  const fileName = sourceName ? `${name}-${sourceName}` : name;

  const title = `Workflow data · ${name}`;
  const description = `Data captured at this node during the run.${sourceLabels.length === 1 ? ` Source: ${sourceLabels[0]}.` : ''}`;

  return (
    <>
      {inDialog ? (
        <DialogHeader>
          <DialogTitle className="break-words">{title}</DialogTitle>
          <DialogDescription>{description}</DialogDescription>
        </DialogHeader>
      ) : (
        <header className="grid min-w-0 gap-1">
          <h1 className="m-0 break-words text-xl font-semibold">{title}</h1>
          <p className="text-sm text-muted-foreground">{description}</p>
        </header>
      )}
      {multipleSources && (
        <label className="grid gap-1.5">
          <span>Source</span>
          <NativeSelect value={selectedSource} onChange={(event) => setSource(event.target.value)}>
            {data.sources.map((id, index) => (
              <NativeSelectOption key={id} value={id}>
                {sourceLabels[index] ?? id}
              </NativeSelectOption>
            ))}
          </NativeSelect>
        </label>
      )}
      {selected === undefined ? (
        <div className="min-w-0 space-y-2">
          <p className="text-muted-foreground">
            {data.rowCount.toLocaleString()} {data.rowCount === 1 ? 'row' : 'rows'}.{' '}
            {data.previewTruncated
              ? 'The cached JSON preview is truncated.'
              : 'The cached preview could not be parsed as JSON.'}
          </p>
          <pre className="max-h-[55dvh] overflow-auto whitespace-pre-wrap break-all rounded-md bg-muted p-3">
            {data.preview}
          </pre>
        </div>
      ) : (
        <div className="min-w-0">
          <TablePreview
            key={selectedSource}
            label="Workflow table"
            content={{ name, missing: false, total: rows.length, table: rows, raw }}
          />
        </div>
      )}
      <div className="flex flex-wrap justify-between gap-2">
        <div className="flex flex-wrap gap-2" role="group" aria-label="Export cached data">
          {selected === undefined ? (
            <Button
              className="min-h-11"
              variant="outline"
              onClick={() =>
                download(`${fileName}-preview`, 'txt', raw, 'text/plain;charset=utf-8')
              }
            >
              Export preview
            </Button>
          ) : (
            <>
              <Button
                className="min-h-11"
                variant="outline"
                onClick={() => download(fileName, 'json', raw, 'application/json')}
              >
                Export JSON
              </Button>
              {rows.some((row) => Object.keys(row).length > 0) && (
                <Button
                  className="min-h-11"
                  variant="outline"
                  onClick={() =>
                    download(
                      fileName,
                      'csv',
                      '\uFEFF' + recordsToCsv(rows),
                      'text/csv;charset=utf-8',
                    )
                  }
                >
                  Export CSV
                </Button>
              )}
            </>
          )}
        </div>
        {inDialog ? (
          <DialogClose asChild>
            <Button className="min-h-11" variant="ghost">
              Close
            </Button>
          </DialogClose>
        ) : (
          <Button className="min-h-11" variant="ghost" onClick={onClose}>
            Close
          </Button>
        )}
      </div>
    </>
  );
}
