import { useEffect, useRef, useState, type PointerEvent as ReactPointerEvent, type ReactNode } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Button } from '@/components/ui/button';
import {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogTitle,
  DialogTrigger,
} from '@/components/ui/dialog';
import { DropdownMenu } from 'radix-ui';
import { Input } from '@/components/ui/input';
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select';
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs';
import { Textarea } from '@/components/ui/textarea';
import { ChevronDown, Maximize2 } from './icons';
import { api } from './api';
import {
  DataTypesPanel,
  SemanticsPanel,
  StandardPanel,
  ValidationPanel,
} from './ConnectorPipelinePanels';
import {
  newPipeline,
  scalarTypes,
  type ConnectorPipeline,
  type ConnectorPreviewInfo,
  type ConnectorSample,
  type EditConnectorSettings,
  type PipelinePreview,
  type ValidationSettings,
} from './connectorPipeline';
import { incomingSources } from './dataInputs';
import { useWorkspace } from './store';
import type { Component, Definition } from './types';
import './connector-settings.css';

const stages = ['Connection', 'Standard', 'Data types', 'Semantics', 'Validation'];
const stageKeys = ['structure', 'types', 'semantics', 'validation'] as const;
const same = (left: unknown, right: unknown) => JSON.stringify(left) === JSON.stringify(right);
const noPipeline = newPipeline();
const dateLabel = (time: string) => new Date(time).toLocaleString();
type Direction = 'outgoing' | 'incoming';

interface Props {
  component: Component;
  definition: Definition;
  disabled: boolean;
  running: boolean;
  openOnMount?: boolean;
  onOpenChange?: (open: boolean) => void;
  sidebar?: ReactNode;
  onSave: (component: Component) => Promise<void>;
  connection: (
    component: Component,
    locked: boolean,
    update: EditConnectorSettings,
    direction?: Direction,
  ) => ReactNode;
}

export function ConnectorSettingsEditor(props: Props) {
  const [open, setOpen] = useState(false);
  const [offset, setOffset] = useState({ x: 0, y: 0 });
  const drag = useRef<{ x: number; y: number; left: number; top: number } | null>(null);
  const startDrag = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (event.button !== 0) return;
    drag.current = { x: event.clientX, y: event.clientY, left: offset.x, top: offset.y };
    event.currentTarget.setPointerCapture(event.pointerId);
  };
  const moveDrag = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (!drag.current) return;
    setOffset({
      x: Math.max(-window.innerWidth / 2 + 120, Math.min(window.innerWidth / 2 - 120, drag.current.left + event.clientX - drag.current.x)),
      y: Math.max(-window.innerHeight / 2 + 40, Math.min(window.innerHeight / 2 - 40, drag.current.top + event.clientY - drag.current.y)),
    });
  };
  useEffect(() => {
    if (props.openOnMount) setOpen(true);
  }, [props.openOnMount]);
  const modal = useQuery({ queryKey: ['view-preferences'], queryFn: () => api<{ connectorSettingsModal: boolean }>('/view-preferences') }).data?.connectorSettingsModal ?? true;
  const label =
    props.definition.type === 'runpltsim' ? 'Plant Simulation' : props.definition.displayName;
  return (
    <Dialog open={open} onOpenChange={(nextOpen) => { setOpen(nextOpen); if (!nextOpen) setOffset({ x: 0, y: 0 }); props.onOpenChange?.(nextOpen); }} modal={modal}>
      <DialogTrigger asChild>
        <Button variant="outline" type="button" className="connector-expand">
          <Maximize2 size={16} aria-hidden="true" /> Configure {label}
        </Button>
      </DialogTrigger>
      <div className="connector-settings-inline">
        {props.sidebar}
      </div>
      {open && (
        <DialogContent
          className="connector-settings-dialog"
          style={{ left: `calc(50% + ${offset.x}px)`, top: `calc(50% + ${offset.y}px)` }}
          showCloseButton={false}
          onInteractOutside={(event) => { if (modal) event.preventDefault(); }}
          onKeyDown={(event) => event.stopPropagation()}
        >
          <div className="connector-settings-heading" onPointerDown={startDrag} onPointerMove={moveDrag} onPointerUp={() => { drag.current = null; }} onLostPointerCapture={() => { drag.current = null; }}>
            <DialogTitle>{props.component.name}</DialogTitle>
            <DialogDescription>Connector settings</DialogDescription>
          </div>
          <ConnectorSettingsContent {...props} />
        </DialogContent>
      )}
    </Dialog>
  );
}

function ConnectorSettingsContent({
  component,
  definition,
  disabled,
  running,
  connection,
  onSave,
}: Props) {
  const [tab, setTab] = useState(0);
  const [direction, setDirection] = useState<Direction>('outgoing');
  const [sampleSource, setSampleSource] = useState<'saved' | 'latest'>();
  const [settings, setSettings] = useState(component.settings);
  const [draft, setDraft] = useState<ConnectorPipeline>(() =>
    structuredClone(component.pipeline ?? noPipeline),
  );
  const [draftPreview, setDraftPreview] = useState<{ stage: number; value: PipelinePreview }>();
  const [busy, setBusy] = useState('');
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [input, setInput] = useState('');
  const [sourceId, setSourceId] = useState('');
  const upload = useRef<HTMLInputElement>(null);
  const action = useRef<AbortController | undefined>(undefined);
  const pendingSample = useRef<{ stage: number; capturedAt: string } | undefined>(undefined);
  const client = useQueryClient();
  const document = useWorkspace((state) => state.document);
  const sourceNodes = incomingSources(document, component.id);
  const plant = component.type === 'runpltsim';
  const outgoing = plant && direction === 'outgoing';
  const activeStage = outgoing ? 0 : tab;
  const base = component.pipeline ?? noPipeline;
  const prerequisite =
    activeStage > 0 && !component.pipeline
      ? 0
      : activeStage > 1 && base.savedThrough < activeStage - 1
        ? activeStage - 1
        : -1;
  const locked = disabled || Boolean(busy) || prerequisite >= 0;
  const apiPath = `/connector-settings/${encodeURIComponent(component.id)}`;
  const cacheKey = ['connector-samples', component.id];
  const info = useQuery({
    queryKey: cacheKey,
    queryFn: ({ signal }) => api<ConnectorPreviewInfo>(apiPath, 'GET', undefined, signal),
    refetchInterval: 2000,
  });
  const latestRun = info.data?.latest;
  const sample = info.data?.sample;
  const useLatestRun = !outgoing && (sampleSource ?? (sample ? 'saved' : latestRun ? 'latest' : 'saved')) === 'latest';
  const selectedSample = useLatestRun ? latestRun : sample;
  const through = activeStage === 4 && base.savedThrough < 4 ? 3 : activeStage;
  const throughSaved =
    prerequisite >= 0 ? Math.max(0, Math.min(through, base.savedThrough)) : through;
  const researchComponent = { ...component, settings: {} };
  const activeDraftPreview = draftPreview?.stage === activeStage ? draftPreview.value : undefined;
  const requestPreview = (pipeline: ConnectorPipeline, to: number, signal?: AbortSignal) =>
    api<PipelinePreview>(
      apiPath + '/preview',
      'POST',
      {
        component: { ...researchComponent, pipeline },
        through: to,
        describe: activeStage === 1,
        latestRunAt: useLatestRun ? latestRun?.capturedAt : undefined,
      },
      signal,
    );
  const committedPreview = useQuery({
    queryKey: [
      'connector-preview',
      component.id,
      useLatestRun,
      selectedSample?.capturedAt,
      activeStage,
      throughSaved,
      base,
    ],
    queryFn: ({ signal }) => requestPreview(base, throughSaved, signal),
    enabled: Boolean(selectedSample && !activeDraftPreview && activeStage > 0 && !outgoing),
    staleTime: Infinity,
    retry: false,
  });
  const preview = activeDraftPreview ?? committedPreview.data;
  const validationReady = activeStage !== 4 || !!preview?.semantics;
  const tableColumns = preview?.semantics?.columns ?? [];
  const validation: ValidationSettings = {
    ...draft.validation,
    columns: tableColumns.length
      ? tableColumns.map((column) => {
          const previous = draft.validation.columns.find((item) => item.name === column.name);
          const prescribed =
            [...base.semantics].reverse().find((rule) => rule.output === column.name && rule.type)
              ?.type || base.types[column.name];
          return {
            name: column.name,
            type:
              column.type === 'null'
                ? (previous?.type ?? (scalarTypes.includes(prescribed) ? prescribed : 'string'))
                : column.type === 'integer' && prescribed === 'number'
                  ? 'number'
                  : column.type,
            nullable: previous?.nullable ?? column.nullable,
          };
        })
      : draft.validation.columns,
  };
  useEffect(() => () => action.current?.abort(), []);

  const editSettings: EditConnectorSettings = (change) =>
    setSettings((previous) => {
      const updated = structuredClone(previous);
      change(updated);
      return updated;
    });
  const changeDraft = (patch: Partial<ConnectorPipeline>) => {
    setDraft((previous) => ({ ...previous, ...patch }));
    setDraftPreview(undefined);
    setError('');
    setNotice('');
  };
  const runAction = async (label: string, run: (signal: AbortSignal) => Promise<void>) => {
    if (action.current) return;
    const controller = new AbortController();
    action.current = controller;
    setBusy(label);
    setError('');
    setNotice('');
    try {
      await run(controller.signal);
    } catch (failure) {
      if (!controller.signal.aborted)
        setError(failure instanceof Error ? failure.message : String(failure));
    } finally {
      action.current = undefined;
      setBusy('');
    }
  };
  const storeSample = (data: ConnectorSample) => {
    client.setQueryData<ConnectorPreviewInfo>(cacheKey, (before) => ({
      latest: before?.latest ?? null,
      sample: data,
    }));
    pendingSample.current = undefined;
    setSampleSource('saved');
    setDraftPreview(undefined);
  };
  const refreshSample = async (file?: File) =>
    runAction(file ? 'Opening sample…' : 'Fetching sample…', async (signal) => {
      if (file && file.size > 12 * 1024 * 1024) throw new Error('Sample files can be up to 12 MB.');
      const request = file
        ? { fileName: file.name, fileJson: await file.text() }
        : {
            input: input.trim() ? JSON.parse(input) : null,
            sourceId: sourceId || sourceNodes[0]?.id,
          };
      const data = await api<ConnectorSample>(
        apiPath + '/sample',
        'POST',
        { component: { ...component, settings }, ...request },
        signal,
      );
      storeSample(data);
      setNotice('Sample saved.');
    });
  const saveLatestAsSample = async (changed: boolean, signal: AbortSignal) => {
    const capturedAt = latestRun?.capturedAt;
    if (outgoing || !useLatestRun || !capturedAt) return false;
    if (changed) pendingSample.current = { stage: activeStage, capturedAt };
    const pending = pendingSample.current;
    if (pending?.stage !== activeStage || pending.capturedAt !== capturedAt) return false;
    try {
      const data = await api<ConnectorSample>(
        apiPath + '/sample',
        'POST',
        { component: researchComponent, latestRunAt: capturedAt },
        signal,
      );
      storeSample(data);
      return true;
    } catch (failure) {
      throw new Error(
        `Settings saved, but the configuration sample could not be replaced. ${failure instanceof Error ? failure.message : String(failure)}`,
      );
    }
  };
  const draftForStage = (): ConnectorPipeline => {
    switch (activeStage) {
      case 1:
        return { ...base, structure: draft.structure };
      case 2:
        return { ...base, types: draft.types };
      case 3:
        return { ...base, semantics: draft.semantics };
      case 4:
        return { ...base, validation };
      default:
        return base;
    }
  };
  const saveStage = () =>
    runAction('Saving…', async (signal) => {
      if (activeStage === 0) {
        const savedSettings = !plant ? settings : outgoing
          ? { ...settings, pltsim_data_table_return: component.settings.pltsim_data_table_return }
          : { ...component.settings, pltsim_data_table_return: settings.pltsim_data_table_return };
        const changed = !same(savedSettings, component.settings);
        if (changed || !component.pipeline) {
          await onSave({ ...component, settings: savedSettings, pipeline: base });
          setDraftPreview(undefined);
        }
        const sampleSaved = await saveLatestAsSample(changed, signal);
        setNotice(
          sampleSaved ? 'Connection saved. Configuration sample replaced.' : 'Connection saved.',
        );
        return;
      }
      const pipeline = draftForStage();
      const result = await requestPreview(pipeline, activeStage, signal);
      setDraftPreview({ stage: activeStage, value: result });
      if (result.stageError || (activeStage === 4 && !result.valid)) return;
      if (activeStage === 4)
        pipeline.validation = { ...pipeline.validation, schema: result.generatedSchema };
      const key = stageKeys[activeStage - 1];
      const changed = !same(pipeline[key], base[key]);
      pipeline.savedThrough = Math.max(activeStage, base.savedThrough);
      if (changed || pipeline.savedThrough !== base.savedThrough) {
        await onSave({ ...component, pipeline });
        if (activeStage === 4)
          setDraft((previous) => ({ ...previous, validation: pipeline.validation }));
      }
      const sampleSaved = await saveLatestAsSample(
        changed || pipeline.savedThrough !== base.savedThrough,
        signal,
      );
      setNotice(
        `${stages[activeStage]} saved.${sampleSaved ? ' Configuration sample replaced.' : ''}`,
      );
    });
  const testDraft = () =>
    runAction('Running preview…', async (signal) => {
      const value = await requestPreview(draftForStage(), activeStage, signal);
      setDraftPreview({ stage: activeStage, value });
    });
  const tabChanged = (value: string) => {
    setDraftPreview(undefined);
    setTab(Number(value));
    setNotice('');
    setError('');
  };
  const draftComponent = { ...component, settings };
  const formLocked = disabled || Boolean(busy);
  const showDataActions = activeStage === 0 && (!plant || outgoing);
  const sourceMessage = useLatestRun
    ? latestRun
      ? `Latest run · ${dateLabel(latestRun.capturedAt)}. Saving changes replaces the configuration sample.`
      : 'Run this connector to make its data available here.'
    : sample
      ? `Saved sample � ${sample.source} � ${dateLabel(sample.capturedAt)}`
      : 'No sample saved';
  const previewFailure = preview?.stageError ?? (committedPreview.error as Error | null)?.message;
  const showContext = !outgoing && activeStage > 0;
  const samplePicker = (
    <label className="connector-sample-source">
      <span>Preview data</span>
      <NativeSelect
        value={useLatestRun ? 'latest' : 'saved'}
        disabled={Boolean(busy)}
        onChange={(event) => {
          setSampleSource(event.target.value === 'latest' ? 'latest' : 'saved');
          setDraftPreview(undefined);
          setError('');
          setNotice('');
        }}
      >
        <NativeSelectOption value="saved">Saved configuration sample</NativeSelectOption>
        <NativeSelectOption value="latest">Latest run</NativeSelectOption>
      </NativeSelect>
    </label>
  );
  const stageContent = (
    <>
      {showContext && (
        <div className="connector-stage-context">
          {samplePicker}
          <span>{sourceMessage}</span>
          {committedPreview.isFetching && <span role="status">Loading preview…</span>}
        </div>
      )}
      {prerequisite >= 0 && (
        <p className="connector-warning">
          Save {stages[prerequisite]} before configuring this tab.
        </p>
      )}
      {previewFailure && showContext && (
        <p role="alert" className="connector-error">
          {previewFailure}
        </p>
      )}
      {activeStage === 0 && (
        <>
          {plant && <p className="connector-direction-description">
            {outgoing ? 'Configure what is sent to Plant Simulation and how it runs.' : 'Choose the DataTable to read from Plant Simulation.'}
          </p>}
          <div
            className={
              definition.editorKind === 'api' ? 'connector-api' : 'connector-connection-fields'
            }
          >
            {connection(draftComponent, formLocked, editSettings, plant ? direction : undefined)}
          </div>
          {showDataActions && (
            <section className="connector-sample">
              <h3>Test sample</h3>
              {!outgoing && (component.type !== 'excel' || sample || latestRun) && samplePicker}
              <p>{sourceMessage}</p>
              {(component.type === 'api' || outgoing) && (
                <details className="connector-options">
                  <summary>Supply an input table</summary>
                  <div className="connector-option-content">
                    {plant && sourceNodes.length > 1 && (
                      <label className="field">
                        <span>Input source</span>
                        <NativeSelect
                          value={sourceId || sourceNodes[0].id}
                          disabled={formLocked}
                          onChange={(event) => setSourceId(event.target.value)}
                        >
                          {sourceNodes.map((source) => (
                            <NativeSelectOption value={source.id} key={source.id}>
                              {source.name}
                            </NativeSelectOption>
                          ))}
                        </NativeSelect>
                      </label>
                    )}
                    <label className="field">
                      <span>Input table JSON</span>
                      <Textarea
                        className="connector-code"
                        rows={5}
                        disabled={formLocked}
                        value={input}
                        placeholder={'{"table":[{"Order":"A123"}]}'}
                        onChange={(event) => setInput(event.target.value)}
                      />
                    </label>
                    <label className="field">
                      <span>Load input table from file</span>
                      <Input
                        type="file"
                        accept=".json,application/json"
                        disabled={formLocked}
                        onChange={async (event) => {
                          const file = event.target.files?.[0];
                          if (file) setInput(await file.text());
                        }}
                      />
                    </label>
                  </div>
                </details>
              )}
              <div className="connector-sample-actions">
                <Button
                  type="button"
                  variant="outline"
                  disabled={formLocked || running}
                  onClick={() => void refreshSample()}
                >
                  {component.type === 'excel' && !sample ? 'Fetch sample from workbook' : 'Fetch data'}
                </Button>
                <DropdownMenu.Root>
                  <DropdownMenu.Trigger asChild>
                    <Button
                      type="button"
                      variant="outline"
                      size="icon"
                      aria-label="Sample sources"
                      disabled={formLocked}
                    >
                      <ChevronDown size={16} aria-hidden="true" />
                    </Button>
                  </DropdownMenu.Trigger>
                  <DropdownMenu.Portal>
                    <DropdownMenu.Content
                      className="connector-sample-menu"
                      align="start"
                      sideOffset={4}
                    >
                      <DropdownMenu.Item onSelect={() => upload.current?.click()}>
                        Select data from file
                      </DropdownMenu.Item>
                    </DropdownMenu.Content>
                  </DropdownMenu.Portal>
                </DropdownMenu.Root>
                <input
                  type="file"
                  accept=".json,application/json"
                  hidden
                  ref={upload}
                  aria-label="Select data from file"
                  onChange={(event) => {
                    const file = event.target.files?.[0];
                    if (file) void refreshSample(file);
                    event.target.value = '';
                  }}
                />
              </div>
            </section>
          )}
        </>
      )}
      {activeStage === 1 && (
        <StandardPanel
          settings={draft.structure}
          preview={preview}
          disabled={locked}
          change={(patch) => changeDraft({ structure: { ...draft.structure, ...patch } })}
        />
      )}
      {activeStage === 2 && (
        <DataTypesPanel
          settings={draft.types}
          preview={preview}
          disabled={locked}
          change={(types) => changeDraft({ types })}
        />
      )}
      {activeStage === 3 && (
        <SemanticsPanel
          settings={draft.semantics}
          preview={preview}
          disabled={locked}
          change={(semantics) => changeDraft({ semantics })}
        />
      )}
      {activeStage === 4 && (
        <ValidationPanel
          settings={validation}
          preview={preview}
          disabled={locked || !validationReady}
          change={(value) => changeDraft({ validation: value })}
        />
      )}
    </>
  );

  const stageView = outgoing ? (
    <div className="connector-tabs connector-outgoing">
      <section className="connector-stage-panel" aria-label="Outgoing settings">
        {stageContent}
      </section>
    </div>
  ) : (
    <Tabs className="connector-tabs" value={String(activeStage)} onValueChange={tabChanged}>
      <TabsList
        aria-label="Connector settings stages"
        variant="line"
        className="connector-stage-list"
      >
        {stages.map((label, index) => (
          <TabsTrigger disabled={Boolean(busy)} key={label} value={String(index)}>
            {label}
          </TabsTrigger>
        ))}
      </TabsList>
      <TabsContent
        value={String(activeStage)}
        key={activeStage.toString()}
        className="connector-stage-panel"
      >
        {stageContent}
      </TabsContent>
    </Tabs>
  );

  return (
    <>
      {plant ? (
        <Tabs
          value={direction}
          onValueChange={(value) => {
            setDirection(value as Direction);
            setNotice('');
            setError('');
          }}
          className="connector-directions"
        >
          <TabsList aria-label="Plant Simulation direction">
            <TabsTrigger value="outgoing" disabled={Boolean(busy)}>
              Outgoing
            </TabsTrigger>
            <TabsTrigger value="incoming" disabled={Boolean(busy)}>
              Incoming
            </TabsTrigger>
          </TabsList>
          <TabsContent value={direction} key={direction} className="connector-direction-panel">
            {stageView}
          </TabsContent>
        </Tabs>
      ) : (
        stageView
      )}
      <footer className="connector-settings-footer">
        <div className="connector-feedback">
          {busy && <span role="status">{busy}</span>}
          {error && (
            <span role="alert" className="connector-error">
              {error}
            </span>
          )}
          {notice && <span role="status">{notice}</span>}
          {info.error && (
            <span role="alert" className="connector-error">
              {info.error.message}
            </span>
          )}
        </div>
        <div className="connector-footer-actions">
          {busy && busy !== 'Saving…' && (
            <Button variant="outline" type="button" onClick={() => action.current?.abort()}>
              Cancel request
            </Button>
          )}
          {activeStage > 0 && (
            <Button
              variant="outline"
              type="button"
              onClick={() => void testDraft()}
              disabled={locked || !selectedSample || !validationReady}
            >
              Preview changes
            </Button>
          )}
          {!disabled && (
            <Button
              type="button"
              disabled={locked || !validationReady || (activeStage > 0 && !selectedSample)}
              onClick={() => void saveStage()}
            >
              Save {stages[activeStage]}
            </Button>
          )}
          <DialogClose asChild>
            <Button type="button" variant="outline" disabled={Boolean(busy)}>
              Close
            </Button>
          </DialogClose>
        </div>
      </footer>
    </>
  );
}
