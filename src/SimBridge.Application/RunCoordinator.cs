using System.Text.Json;
using System.Text.Json.Nodes;

namespace SimBridge.Application;

public sealed record RunEvent(long Sequence, string RunId, string? NodeId, string? Action, string Status, string Message, DateTimeOffset Timestamp)
{
    public string? SourceNodeId { get; init; }
    public string? TargetNodeId { get; init; }
    public bool? GateOpen { get; init; }
    public FlowNodeData? Data { get; init; }
}
public sealed record NodeRetry(string Id, string NodeId, bool Configuring);
public sealed record ConnectorRunPreview(DateTimeOffset CapturedAt, ConnectorPipelinePreview Preview,
    [property: System.Text.Json.Serialization.JsonIgnore] JsonArray Rows);
public sealed record RunSnapshot(string Id, long Revision, string Status, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, IReadOnlyList<RunEvent> Events)
{
    public IReadOnlyList<NodeRetry> NodeRetries { get; init; } = Array.Empty<NodeRetry>();
    public IReadOnlyList<ConnectorRuntime.Breakpoint> Breakpoints { get; init; } = Array.Empty<ConnectorRuntime.Breakpoint>();
    public IReadOnlyList<string> PlannedNodeIds { get; init; } = Array.Empty<string>();
    public IReadOnlyDictionary<string, FlowNodeData> NodeData { get; init; } = new Dictionary<string, FlowNodeData>();
    public string? TriggerNodeId { get; init; }
    public bool Recurring { get; init; }
}

public sealed record RunUpdate(RunSnapshot Snapshot, bool Reset, long FirstSequence);
public sealed record RunHistoryEntry(string Id, string WorkflowName, long Revision, string Status, string Trigger,
    string? TriggerNode, DateTimeOffset StartedAt, DateTimeOffset FinishedAt, string? FailedNode, string? Error,
    IReadOnlyDictionary<string, FlowNodeData>? RecordPreviews);

public sealed class RunCoordinator : IAsyncDisposable
{
    private const int EventLimit = 2000;
    private const int HistoryLimit = 20;
    private readonly object gate = new();
    private readonly List<RunHistoryEntry> history = [];
    private readonly string? historyPath;
    private bool keepRecordPreviews;
    private RunEvent? lastFailure;
    private readonly ConnectorRuntime runtime = new();
    private CancellationTokenSource? cancellation;
    private Task? execution;
    private bool fetchingConnectorSample;
    private RunSnapshot? current;
    private readonly List<RunEvent> events = new();
    private readonly Dictionary<string, FlowNodeData> nodeData = new(StringComparer.OrdinalIgnoreCase);
    private sealed class PendingRetry
    {
        public TaskCompletionSource<FlowExecutor.RetrySettings?> Signal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public FlowExecutor.RetrySettings? Settings { get; set; }
    }
    private readonly Dictionary<NodeRetry, PendingRetry> nodeRetries = new();
    private readonly List<string> logs = new();
    private long sequence;
    private readonly Dictionary<string, ConnectorRunPreview> connectorPreviews = new(StringComparer.OrdinalIgnoreCase);
    public RunCoordinator(string? historyPath = null)
    {
        this.historyPath = historyPath;
        runtime.MessageLogged += Log;
        if (!File.Exists(historyPath)) return;
        try
        {
            var entries = JsonSerializer.Deserialize<RunHistoryEntry[]>(File.ReadAllText(historyPath)) ?? [];
            history.AddRange(entries.TakeLast(HistoryLimit).Select(entry => entry with { RecordPreviews = null }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log("Could not read run history: " + ex.Message);
        }
    }

    public void ClearCurrent()
    {
        lock (gate)
        {
            if (cancellation is not null) return;
            current = null;
            events.Clear();
            nodeData.Clear();
            connectorPreviews.Clear();
        }
    }

    public RunSnapshot? Get()
    {
        lock (gate) return current is null ? null : Snapshot(events.ToArray(), new Dictionary<string, FlowNodeData>(nodeData));
    }

    public RunUpdate? GetUpdate(string? runId, long after, bool finished)
    {
        lock (gate)
        {
            if (current is null) return null;
            if (current.Id == runId && finished && current.FinishedAt is not null && after == sequence) return null;
            var firstSequence = events.Count == 0 ? 1 : events[0].Sequence;
            var reset = current.Id != runId || after < firstSequence - 1 || after > sequence;
            if (reset) return new(Get()!, true, firstSequence);

            var startIndex = (int)(after - firstSequence + 1);
            var delta = startIndex == events.Count ? [] : events.GetRange(startIndex, events.Count - startIndex).ToArray();
            var changedData = new Dictionary<string, FlowNodeData>();
            foreach (var item in delta)
                if (item.NodeId is { } nodeId && nodeData.TryGetValue(nodeId, out var data))
                    changedData[nodeId] = data;
            return new(Snapshot(delta, changedData), false, firstSequence);
        }
    }

    private RunSnapshot Snapshot(IReadOnlyList<RunEvent> latestEvents, IReadOnlyDictionary<string, FlowNodeData> latestData) =>
        current! with { Events = latestEvents, Breakpoints = runtime.Breakpoints, NodeData = latestData, NodeRetries = nodeRetries.Keys.ToArray() };

    public (RunHistoryEntry[] Entries, bool KeepRecordPreviews) History()
    {
        lock (gate) return (history.AsEnumerable().Reverse().ToArray(), keepRecordPreviews);
    }

    public void ClearHistory()
    {
        lock (gate)
        {
            if (historyPath is not null) File.Delete(historyPath);
            history.Clear();
        }
    }

    public void KeepRecordPreviews(bool enabled)
    {
        lock (gate)
        {
            keepRecordPreviews = enabled;
            if (!enabled)
                for (var index = 0; index < history.Count; index++)
                    history[index] = history[index] with { RecordPreviews = null };
        }
    }

    private void AddEvent(RunEvent item)
    {
        events.Add(item);
        if (events.Count > EventLimit) events.RemoveAt(0);
        if (item.Status == "failed") lastFailure = item;
    }

    private void RecordHistory(WorkflowDocument workflow, RunSnapshot run)
    {
        string? NodeName(string? id)
        {
            var node = workflow.Graph.Nodes.FirstOrDefault(node => node.Id == id);
            return node is null ? id : workflow.Components.FirstOrDefault(component => component.Id == node.ConnectorId)?.Name ?? id;
        }
        var error = lastFailure?.Message;
        if (error is { Length: > 2000 }) error = error[..2000] + "…";
        history.Add(new(run.Id, workflow.Name, run.Revision, run.Status, run.Recurring ? "scheduled" : "manual",
            NodeName(run.TriggerNodeId), run.StartedAt, run.FinishedAt!.Value, NodeName(lastFailure?.NodeId), error,
            keepRecordPreviews ? nodeData.Take(20).ToDictionary() : null));
        if (history.Count > HistoryLimit) history.RemoveAt(0);
        if (historyPath is null) return;
        var temporary = historyPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(history.Select(entry => entry with { RecordPreviews = null })));
                File.Move(temporary, historyPath, overwrite: true);
            }
            finally { File.Delete(temporary); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log("Could not save run history: " + ex.Message);
        }
    }

    public ConnectorRunPreview? GetConnectorPreview(string id) { lock (gate) return connectorPreviews.GetValueOrDefault(id); }
    public void RetryNode(string runId, string retryId)
    {
        lock (gate)
        {
            var retry = GetPendingRetry(runId, retryId);
            if (retry.Configuring && nodeRetries[retry].Settings?.Pipeline?.HasSavedSchema() != true)
                throw new InvalidOperationException("Save a schema on the Validation tab to continue.");
            ResumeRetry(retry);
        }
    }

    public SaveResult SaveRetrySettings(string runId, string retryId, long revision, ComponentInstance edited,
        IReadOnlyList<WorkflowNodeAction> actions, bool resume, WorkflowRepository repository)
    {
        lock (gate)
        {
            var retry = GetPendingRetry(runId, retryId);
            var document = repository.Get();
            if (document.Revision != revision) throw new RevisionConflictException();
            var node = document.Graph.Nodes.Single(item => item.Id == retry.NodeId);
            var component = document.Components.Single(item => item.Id == node.ConnectorId);
            if (edited.Id != component.Id || edited.Type != component.Type)
                throw new InvalidOperationException("Only the node waiting for retry can be edited.");
            if (actions.Select(action => action.Action).Distinct().Count() != actions.Count ||
                actions.Any(action => node.Actions.All(current => current.Action != action.Action)))
                throw new InvalidOperationException("Retry settings must use the node's existing actions.");

            var connection = ConnectorRegistry.GetDefinition(component.Type).ReadSettings(edited.Settings);
            var changed = !JsonNode.DeepEquals(component.Settings, edited.Settings) ||
                !JsonNode.DeepEquals(JsonSerializer.SerializeToNode(component.Pipeline), JsonSerializer.SerializeToNode(edited.Pipeline));
            component.Settings = edited.Settings;
            component.Pipeline = edited.Pipeline;
            var outputChanged = false;
            foreach (var action in node.Actions)
            {
                if (actions.FirstOrDefault(item => item.Action == action.Action) is not { } output) continue;
                outputChanged |= action.OutputPath != output.OutputPath || action.OutputMode != output.OutputMode;
                action.OutputPath = output.OutputPath;
                action.OutputMode = output.OutputMode;
            }
            if (resume)
            {
                if (retry.Configuring && component.Pipeline?.HasSavedSchema() != true)
                    throw new InvalidOperationException("Save a schema on the Validation tab to continue.");
                var issues = new WorkflowValidator().ForRun(new WorkflowDocument
                {
                    Components = [component],
                    Graph = new WorkflowGraph { Nodes = [node] }
                });
                if (issues.Count > 0) throw new InvalidOperationException(string.Join("\n", issues));
            }
            if (outputChanged)
            {
                var branch = StartTriggers.Select(document, current!.TriggerNodeId);
                var flow = new WorkflowGraphService().Compile(branch.Graph, branch.ToConfig(), branch.Name);
                FlowExecutor.ValidateOutputConflicts(flow);
            }
            var saved = changed || outputChanged ? repository.Save(document) : new SaveResult(document, Array.Empty<Diagnostic>());
            nodeRetries[retry].Settings = new(connection, component.Pipeline, node.Actions);
            if (resume) ResumeRetry(retry);
            return saved;
        }
    }

    private NodeRetry GetPendingRetry(string runId, string retryId)
    {
        var retry = nodeRetries.Keys.FirstOrDefault(item => item.Id == retryId);
        if (current?.Id != runId || cancellation is null || cancellation.IsCancellationRequested || retry is null)
            throw new InvalidOperationException("This node is no longer waiting for retry.");
        return retry;
    }

    private void ResumeRetry(NodeRetry retry)
    {
        nodeRetries.Remove(retry, out var pending);
        pending!.Signal.SetResult(pending.Settings);
    }

    private async Task<(bool Retry, FlowExecutor.RetrySettings? Settings)> WaitForNodeRetryAsync(string nodeId, bool configuring, CancellationToken token)
    {
        var retry = new NodeRetry(Guid.NewGuid().ToString("N"), nodeId, configuring);
        var pending = new PendingRetry();
        lock (gate)
        {
            if (token.IsCancellationRequested) return (false, null);
            nodeRetries.Add(retry, pending);
        }
        try { return (true, await pending.Signal.Task.WaitAsync(token)); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return (false, null); }
        finally { lock (gate) nodeRetries.Remove(retry); }
    }
    public void Resume(string runId, string breakpointId)
    {
        lock (gate)
        {
            if (current?.Id != runId || cancellation is null || cancellation.IsCancellationRequested)
                throw new InvalidOperationException("This run is no longer active.");
            runtime.Resume(breakpointId);
        }
    }
    public string[] Logs() { lock (gate) return logs.ToArray(); }
    public void Log(string message) { lock (gate) { logs.Add(message); if (logs.Count > 2000) logs.RemoveAt(0); } }
    public bool IsRunning { get { lock (gate) return cancellation is not null; } }

    public RunSnapshot Start(WorkflowDocument snapshot, string? nodeId = null, Action<long, ConnectorConfigFile>? captureSchemaProposals = null,
        bool recurring = false, Action? onRecurringFailure = null)
    {
        lock (gate)
        {
            if (cancellation is not null) throw new InvalidOperationException("A workflow is already running.");
            if (fetchingConnectorSample) throw new InvalidOperationException("Wait for the connector sample to finish fetching.");
            snapshot = StartTriggers.Select(snapshot, nodeId);
            var triggerNodeId = nodeId ?? snapshot.Graph.Nodes.FirstOrDefault(node =>
                snapshot.Components.Any(component => component.Id == node.ConnectorId && component.Type == "start"))?.Id;
            var diagnostics = new WorkflowValidator().ForRun(snapshot);
            if (diagnostics.Count > 0) throw new InvalidOperationException(string.Join("\n", diagnostics));
            var flow = new WorkflowGraphService().Compile(snapshot.Graph, snapshot.ToConfig(), snapshot.Name);
            if (!flow.ExecutionNodes.Any(node => node.Steps.Count > 0)) throw new InvalidOperationException("Enable at least one action before running.");
            var config = snapshot.ToConfig();
            runtime.SchemaProposalSink = captureSchemaProposals is null ? null :
                instance => captureSchemaProposals(snapshot.Revision, new ConnectorConfigFile { Connectors = new() { instance } });
            cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            events.Clear(); nodeData.Clear(); sequence = 0; lastFailure = null;
            current = new RunSnapshot(Guid.NewGuid().ToString("N"), snapshot.Revision, "running", DateTimeOffset.UtcNow, null, Array.Empty<RunEvent>())
            {
                PlannedNodeIds = snapshot.Graph.Nodes.Where(node => snapshot.Components.Any(component => component.Id == node.ConnectorId && component.Enabled)).Select(node => node.Id).ToArray(),
                TriggerNodeId = triggerNodeId,
                Recurring = recurring
            };
            var started = Get()!;
            execution = Task.Run(async () =>
            {
                var executor = new FlowExecutor(runtime)
                {
                    RequireSavedConnectorSchema = true,
                    WaitForNodeRetry = recurring ? null : WaitForNodeRetryAsync
                };
                executor.ConnectorPreview += (id, preview, rows) =>
                {
                    lock (gate) connectorPreviews[id] = new(DateTimeOffset.UtcNow, preview, rows);
                };
                executor.StepProgress += result =>
                {
                    lock (gate)
                    {
                        var node = snapshot.Graph.Nodes.First(n => n.ConnectorId == result.Step.ConnectorId);
                        if (result.Data is not null) nodeData[node.Id] = result.Data;
                        AddEvent(new(++sequence, current!.Id, node.Id, result.Step.Action, result.Status, result.Message, DateTimeOffset.UtcNow) { GateOpen = result.GateOpen });
                    }
                };
                executor.ConnectionProgress += result =>
                {
                    lock (gate)
                    {
                        var source = snapshot.Graph.Nodes.FirstOrDefault(node => node.Id == result.SourceNodeId);
                        var target = snapshot.Graph.Nodes.FirstOrDefault(node => node.Id == result.TargetNodeId);
                        var sourceName = snapshot.Components.FirstOrDefault(component => component.Id == source?.ConnectorId)?.Name ?? result.SourceNodeId;
                        var targetName = snapshot.Components.FirstOrDefault(component => component.Id == target?.ConnectorId)?.Name ?? result.TargetNodeId;
                        AddEvent(new(++sequence, current!.Id, null, null, result.Status,
                            $"{sourceName} → {targetName}: {result.Message}", DateTimeOffset.UtcNow)
                        { SourceNodeId = result.SourceNodeId, TargetNodeId = result.TargetNodeId });
                    }
                };
                string status;
                try
                {
                    var results = await executor.ExecuteAsync(flow, config, token);
                    status = results.Any(r => r.Status == "failed") ? "failed" : results.Any(r => r.Status == "cancelled") || token.IsCancellationRequested ? "cancelled" : "completed";
                }
                catch (Exception ex)
                {
                    status = "failed";
                    lock (gate) AddEvent(new(++sequence, current!.Id, null, null, status, ex.Message, DateTimeOffset.UtcNow));
                }
                try { captureSchemaProposals?.Invoke(snapshot.Revision, config); }
                catch (Exception ex)
                {
                    status = "failed";
                    lock (gate) AddEvent(new(++sequence, current!.Id, null, null, status, "Could not save input schema proposal: " + ex.Message, DateTimeOffset.UtcNow));
                }
                if (recurring && status == "failed")
                {
                    try { onRecurringFailure?.Invoke(); }
                    catch (Exception ex) { Log("Could not disable recurring Start: " + ex.Message); }
                }
                lock (gate)
                {
                    runtime.SchemaProposalSink = null;
                    current = current! with { Status = status, FinishedAt = DateTimeOffset.UtcNow };
                    RecordHistory(snapshot, current);
                    cancellation!.Dispose(); cancellation = null;
                }
            });
            return started;
        }
    }

    public async Task<System.Text.Json.Nodes.JsonArray> FetchConnectorSampleAsync(ComponentInstance component, WorkflowData input, CancellationToken token)
    {
        var definition = ConnectorRegistry.GetDefinition(component.Type);
        lock (gate)
        {
            if (cancellation is not null || fetchingConnectorSample)
                throw new InvalidOperationException("Wait for the active run or sample fetch to finish.");
            fetchingConnectorSample = true;
        }
        try
        {
            var connector = ConnectorRegistry.Build(new()
            {
                Id = component.Id, Name = component.Name, ConnectorType = component.Type,
                Settings = definition.ReadSettings(component.Settings)
            });
            return await connector.FetchPipelineInputAsync(input, token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException($"{component.Name}: Fetching sample data timed out."); }
        catch (System.Data.Common.DbException ex)
        { throw new InvalidOperationException($"{component.Name}: {ex.Message}", ex); }
        finally { lock (gate) fetchingConnectorSample = false; }
    }

    public void Cancel(string id) { lock (gate) { if (current?.Id != id) throw new InvalidOperationException("Run not found."); cancellation?.Cancel(); } }
    public async ValueTask DisposeAsync()
    {
        Task? pending;
        lock (gate) { cancellation?.Cancel(); pending = execution; }
        if (pending is not null) await pending;
    }
}

internal sealed class WorkflowValidator
{
    public List<string> ForRun(WorkflowDocument document)
    {
        var errors = new List<string>();
        foreach (var component in document.Components.Where(component => component.Enabled))
        {
            var definition = ConnectorRegistry.GetDefinition(component.Type);
            foreach (var field in definition.Fields.Where(f => f.Required))
                if (string.IsNullOrWhiteSpace(component.Settings[field.Key]?.ToString())) errors.Add($"{component.Name}: {field.Label} is required.");
        }
        return errors;
    }
}
