using System.IO;
using System.Text.Json.Nodes;

namespace SimBridge;

public sealed class FlowExecutor(ConnectorRuntime runtime)
{
    private sealed record NodeExecutionResult(bool Active, List<FlowStepResult> Results, WorkflowData Data);
    public sealed record ConnectionResult(string SourceNodeId, string TargetNodeId, string Status, string Message);
    public bool RequireSavedConnectorSchema { get; init; }
    public Func<string, bool, CancellationToken, Task<(bool Retry, RetrySettings? Settings)>>? WaitForNodeRetry { get; init; }
    public sealed record RetrySettings(ConnectorSettings Connection, ConnectorPipelineSettings? Pipeline, IReadOnlyList<WorkflowNodeAction> Actions);
    public event Action<FlowStepResult>? StepProgress;
    public event Action<ConnectionResult>? ConnectionProgress;
    public event Action<string, ConnectorPipelinePreview, JsonArray>? ConnectorPreview;

    public async Task<List<FlowStepResult>> ExecuteAsync(ConnectorFlow flow, ConnectorConfigFile config, CancellationToken token = default)
    {
        using var runCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        token = runCancellation.Token;

        ValidateOutputConflicts(flow);

        var tasks = new Dictionary<string, Task<NodeExecutionResult>>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in flow.ExecutionNodes)
        {
            var dependencies = node.Dependencies.Select(dependency => (dependency, Task: tasks.TryGetValue(dependency.SourceNodeId, out var task)
                ? task : throw new InvalidOperationException("Workflow execution nodes are not in dependency order."))).ToArray();
            tasks[node.NodeId] = ExecuteAfterDependenciesAsync(node.NodeId, dependencies, node.Steps, config, runCancellation);
        }
        var nodeResults = await Task.WhenAll(flow.ExecutionNodes.Select(node => tasks[node.NodeId]));
        return nodeResults.SelectMany(result => result.Results).ToList();
    }

    public static void ValidateOutputConflicts(ConnectorFlow flow)
    {
        var nodes = flow.ExecutionNodes.ToDictionary(node => node.NodeId, StringComparer.OrdinalIgnoreCase);
        foreach (var node in flow.ExecutionNodes)
            if (node.Dependencies.Any(dependency => !nodes.ContainsKey(dependency.SourceNodeId)))
                throw new InvalidOperationException($"Workflow node '{node.NodeId}' has an unresolved dependency.");

        bool DependsOn(string nodeId, string possibleAncestor, HashSet<string>? visited = null)
        {
            visited ??= new(StringComparer.OrdinalIgnoreCase);
            if (!visited.Add(nodeId)) throw new InvalidOperationException("The workflow execution plan contains a cycle.");
            foreach (var dependency in nodes[nodeId].Dependencies)
            {
                if (dependency.SourceNodeId.Equals(possibleAncestor, StringComparison.OrdinalIgnoreCase)) return true;
                if (DependsOn(dependency.SourceNodeId, possibleAncestor, new HashSet<string>(visited, StringComparer.OrdinalIgnoreCase))) return true;
            }
            return false;
        }

        var outputs = flow.ExecutionNodes.SelectMany(node => node.Steps
                .Where(step => step.Enabled && (step.Action is "save_json" or "create_pdf") && !string.IsNullOrWhiteSpace(step.OutputPath))
                .Select(step => new { node.NodeId, Step = step, Path = step.Action == "create_pdf" ? CreatePdfComponent.ResolvePdfPath(step.OutputPath) : JsonFiddlerConnector.ResolveDataFile(step.OutputPath) }))
            .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var output in outputs)
        {
            var writers = output.ToList();
            for (var left = 0; left < writers.Count; left++)
                for (var right = left + 1; right < writers.Count; right++)
                    if (!writers[left].NodeId.Equals(writers[right].NodeId, StringComparison.OrdinalIgnoreCase) &&
                        !DependsOn(writers[left].NodeId, writers[right].NodeId) &&
                        !DependsOn(writers[right].NodeId, writers[left].NodeId))
                        throw new InvalidOperationException($"Parallel workflow branches cannot write to the same output file: {writers[left].Step.OutputPath}");
        }
    }

    private async Task<NodeExecutionResult> ExecuteAfterDependenciesAsync(
        string targetNodeId, (FlowDependency Dependency, Task<NodeExecutionResult> Task)[] dependencies, IEnumerable<FlowStep> steps,
        ConnectorConfigFile config, CancellationTokenSource runCancellation)
    {
        var prerequisiteResults = await Task.WhenAll(dependencies.Select(dependency => dependency.Task));
        if (prerequisiteResults.SelectMany(result => result.Results).Any(result => result.Status is "failed" or "cancelled"))
        {
            foreach (var (dependency, _) in dependencies)
                ConnectionProgress?.Invoke(new(dependency.SourceNodeId, targetNodeId, "blocked", "Branch blocked because an upstream component did not complete."));
            return new(false, SkipSteps(steps, "Skipped because an upstream branch did not complete."), new());
        }
        var inputs = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        if (dependencies.Length > 0)
        {
            var anyActive = false;
            for (var index = 0; index < dependencies.Length; index++)
            {
                var dependency = dependencies[index].Dependency;
                if (!prerequisiteResults[index].Active)
                {
                    ConnectionProgress?.Invoke(new(dependency.SourceNodeId, targetNodeId, "skipped", "Branch skipped because its source was inactive."));
                    continue;
                }
                bool matches;
                try { matches = ConditionMatches(dependency, prerequisiteResults[index]); }
                catch (Exception ex)
                {
                    ConnectionProgress?.Invoke(new(dependency.SourceNodeId, targetNodeId, "failed", "Branch condition failed: " + ex.Message));
                    return new(false, FailSteps(steps, ex.Message), new());
                }
                ConnectionProgress?.Invoke(new(dependency.SourceNodeId, targetNodeId,
                    matches ? "selected" : "skipped", matches ? "Branch condition matched." : "Branch condition did not match."));
                if (matches) foreach (var pair in prerequisiteResults[index].Data.Inputs)
                    inputs[pair.Key] = (JsonObject)pair.Value.DeepClone();
                anyActive |= matches;
            }
            if (!anyActive) return new(false, SkipSteps(steps, "Skipped because no incoming branch condition matched."), new());
        }
        var execution = await ExecuteStepsAsync(steps, config, new WorkflowData(inputs), targetNodeId, runCancellation);
        var output = execution.Data.Inputs.Count == 1 ? WorkflowData.From(targetNodeId, execution.Data.RequireSingle()) : execution.Data;
        return new(!execution.Results.Any(result => result.Status is "failed" or "cancelled" || result.GateOpen == false), execution.Results, output);
    }

    private List<FlowStepResult> SkipSteps(IEnumerable<FlowStep> steps, string message)
    {
        var results = steps.Where(step => step.Enabled).Select(step => new FlowStepResult(step, "skipped", message)).ToList();
        foreach (var result in results) StepProgress?.Invoke(result);
        return results;
    }

    private List<FlowStepResult> FailSteps(IEnumerable<FlowStep> steps, string message)
    {
        var enabled = steps.Where(step => step.Enabled).ToList();
        var results = enabled.Select((step, index) => new FlowStepResult(step, index == 0 ? "failed" : "skipped", message)).ToList();
        foreach (var result in results) StepProgress?.Invoke(result);
        return results;
    }

    private static bool ConditionMatches(FlowDependency dependency, NodeExecutionResult source)
    {
        var condition = string.IsNullOrWhiteSpace(dependency.Condition) ? "always" : dependency.Condition;
        if (condition == "always") return true;
        if (condition is "branch_true" or "branch_false")
            return source.Results.Any(result => result.BranchResult == (condition == "branch_true"));
        var rows = source.Data.RequireSingle()["table"]!.AsArray();
        if (condition == "has_records") return rows.Count > 0;
        if (condition == "no_records") return rows.Count == 0;
        if (condition is "field_equals" or "field_not_equals")
        {
            if (string.IsNullOrWhiteSpace(dependency.Field)) throw new InvalidOperationException("A column is required for this connection condition.");
            var matches = rows.Any(row => row!.AsObject().FirstOrDefault(item => item.Key.Equals(dependency.Field, StringComparison.OrdinalIgnoreCase)).Value is { } value &&
                JsonStore.JsonValueToText(value).Equals(dependency.Value, StringComparison.OrdinalIgnoreCase));
            return condition == "field_equals" ? matches : !matches;
        }
        throw new InvalidOperationException($"Unsupported connection condition '{condition}'.");
    }

    private async Task<(List<FlowStepResult> Results, WorkflowData Data)> ExecuteStepsAsync(IEnumerable<FlowStep> steps, ConnectorConfigFile config, WorkflowData data, string nodeId, CancellationTokenSource runCancellation)
    {
        var token = runCancellation.Token;
        var results = new List<FlowStepResult>();
        var responseBaselines = new Dictionary<string, long?>(StringComparer.OrdinalIgnoreCase);
        var gateClosed = false;
        RetrySettings? updated = null;
        foreach (var step in steps)
        {
            bool? gateOpen = null;
            bool? branchResult = null;
            if (gateClosed) { Record("skipped", "Skipped because the gate is closed."); continue; }
            if (token.IsCancellationRequested) { Record("cancelled", "Flow cancelled."); break; }
            if (!step.Enabled) { Record("skipped", "Step disabled."); continue; }
            while (true)
            {
                StepProgress?.Invoke(new FlowStepResult(step, "running", step.Name));
                try
                {
                    var instance = config.Connectors.FirstOrDefault(c => c.Id.Equals(step.ConnectorId, StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidOperationException($"Connector for step '{step.Name}' is missing. Select a configured connector.");
                    if (!instance.Enabled) throw new InvalidOperationException($"Connector '{instance.Name}' is disabled.");
                    if (updated is not null)
                    {
                        instance.Settings = updated.Connection;
                        instance.Pipeline = updated.Pipeline;
                        if (updated.Actions.FirstOrDefault(action => action.Action == step.Action) is { } output)
                        {
                            step.OutputPath = output.OutputPath;
                            step.OutputMode = output.OutputMode;
                        }
                    }
                    var connector = runtime.Resolve(instance);
                    string message;
                    if (connector.RequiresManualResume(step.Action))
                    {
                        StepProgress?.Invoke(new FlowStepResult(step, "waiting", $"{instance.Name}: waiting for manual resume."));
                        await runtime.WaitForResumeAsync(instance.Name, token);
                        message = "Breakpoint resumed.";
                    }
                    else if (step.Action == "start_program" && connector is IRunExternalProgramActions startProgram)
                    {
                        var waitForResponse = steps.Any(action => action.Enabled && action.ConnectorId == step.ConnectorId && action.Action == "wait_for_response");
                        responseBaselines[step.ConnectorId] = startProgram.StartProgram(waitForResponse);
                        message = "Program start requested.";
                    }
                    else if (step.Action == "wait_for_response" && connector is IRunExternalProgramActions waitProgram)
                    {
                        var baseline = responseBaselines.TryGetValue(step.ConnectorId, out var recorded)
                            ? recorded : waitProgram.GetResponseBaseline();
                        StepProgress?.Invoke(new FlowStepResult(step, "waiting", $"{instance.Name}: waiting for response file."));
                        if (UsesPipeline(instance))
                        {
                            var raw = await waitProgram.ReadPipelineResponseAsync(baseline, token);
                            (data, message) = await ProcessConnectorOutputAsync(instance, step, raw, nodeId, token);
                        }
                        else
                        {
                            await waitProgram.WaitForResponseAsync(baseline, token);
                            message = "Response file updated and validated.";
                        }
                    }
                    else if (UsesPipeline(instance) && ConnectorPipeline.IsDataAction(instance.ConnectorType, step.Action))
                    {
                        var raw = await connector.FetchPipelineInputAsync(data.Copy(), token);
                        (data, message) = await ProcessConnectorOutputAsync(instance, step, raw, nodeId, token);
                    }
                    else
                    {
                        if (step.Action == "debug_pause")
                            StepProgress?.Invoke(new FlowStepResult(step, "waiting", $"{instance.Name}: timed pause in progress."));
                        var incoming = data.Copy();
                        var execution = await connector.ExecuteAsync(step, nodeId, incoming.Copy(), token);
                        token.ThrowIfCancellationRequested();
                        data = step.DataBehavior is FlowDataBehavior.PassThrough or FlowDataBehavior.Save ? incoming : execution.Data;
                        gateOpen = execution.GateOpen;
                        branchResult = execution.BranchResult;
                        gateClosed = gateOpen == false;
                        message = execution.Message;

                    }
                    Record("completed", message); runtime.Log($"Flow step '{step.Name}': completed - {message}");
                    break;
                }
                catch (OperationCanceledException) { Record("cancelled", "Flow cancelled."); runtime.Log($"Flow step '{step.Name}': cancelled."); break; }
                catch (Exception ex)
                {
                    Record("failed", ex.Message);
                    runtime.Log($"Flow step '{step.Name}': failed - {ex.Message}");
                    if (ex is ConnectorValidationException validation)
                    {
                        if (validation.BlockWorkflow) runCancellation.Cancel();
                        break;
                    }
                    if (ex is ConnectorStageException) break;
                    if (WaitForNodeRetry is null) break;
                    var retry = await WaitForNodeRetry(nodeId, false, token);
                    updated = retry.Settings ?? updated;
                    if (!retry.Retry || token.IsCancellationRequested)
                    {
                        results.RemoveAt(results.Count - 1);
                        Record("cancelled", "Flow cancelled.");
                        break;
                    }
                    results.RemoveAt(results.Count - 1);
                }
            }
            if (results[^1].Status is "failed" or "cancelled") break;

            void Record(string status, string message)
            {
                var result = new FlowStepResult(step, status, message) { GateOpen = gateOpen, BranchResult = branchResult, Data = status == "completed" ? Summarize(data, step.DataBehavior) : null };
                results.Add(result);
                StepProgress?.Invoke(result);
            }
        }
        return (results, data);
    }

    private bool UsesPipeline(ConnectorInstance instance) =>
        instance.Pipeline is not null || RequireSavedConnectorSchema || WaitForNodeRetry is not null;

    private async Task<(WorkflowData Data, string Message)> ProcessConnectorOutputAsync(ConnectorInstance instance,
        FlowStep step, JsonArray raw, string nodeId, CancellationToken token)
    {
        while (instance.Pipeline?.HasSavedSchema() != true && (RequireSavedConnectorSchema || WaitForNodeRetry is not null))
        {
            ConnectorPreview?.Invoke(instance.Id, new ConnectorPipelinePreview(), raw);
            if (WaitForNodeRetry is null)
                throw new ConnectorStageException($"{instance.Name}: Save a schema on the Validation tab before running on a schedule.");
            StepProgress?.Invoke(new FlowStepResult(step, "waiting",
                $"Configure {instance.Name} using the latest run data, then save Validation and retry."));
            var retry = await WaitForNodeRetry(nodeId, true, token);
            if (!retry.Retry) throw new OperationCanceledException(token);
            token.ThrowIfCancellationRequested();
            instance.Pipeline = retry.Settings?.Pipeline ?? instance.Pipeline;
        }
        var pipeline = instance.Pipeline ?? new ConnectorPipelineSettings();
        var result = await ConnectorPipeline.EvaluateAsync(instance.ConnectorType, raw, pipeline, 4, token, live: true);
        token.ThrowIfCancellationRequested();
        ConnectorPreview?.Invoke(instance.Id, result.Preview, raw);
        if (result.Preview.StageError is { } error) throw new ConnectorStageException(error);
        if (result.Table is null)
            throw new ConnectorValidationException(result.Preview.ValidationError ?? "The table failed validation.", pipeline.Validation.BlockWorkflow);

        var stage = result.Preview.Semantics!;
        foreach (var warning in stage.Warnings) runtime.Log($"{instance.Name}: {warning}");
        var message = $"Validated {stage.RowCount} row(s).";
        if (stage.WarningCount > 0) message += $" {stage.WarningCount} conversion warning(s).";
        return (WorkflowData.From(nodeId, result.Table), message);
    }

    private sealed class ConnectorStageException(string message) : InvalidOperationException(message);

    private static FlowNodeData? Summarize(WorkflowData data, FlowDataBehavior behavior)
    {
        if (data.Inputs.Count == 0) return null;
        var count = data.Inputs.Values.Sum(payload => payload["table"]!.AsArray().Count);
        var node = data.Inputs.Count == 1
            ? (JsonNode)data.Inputs.Values.First().DeepClone()
            : new JsonObject(data.Inputs.Select(pair => KeyValuePair.Create<string, JsonNode?>(pair.Key, pair.Value.DeepClone())));
        var json = node.ToJsonString();
        const int maxPreviewLength = 12000;
        var truncated = json.Length > maxPreviewLength;
        return new(behavior.ToString(), count, data.Inputs.Keys.ToArray(), truncated ? json[..maxPreviewLength] : json, truncated);
    }
}
