using System.Text.Json.Nodes;
using System.IO;

namespace IncoConnector;

public abstract class ConnectorBase
{
    protected ConnectorBase(ConnectorInstance config) => Config = config;
    public ConnectorInstance Config { get; }
    public string Name => Config.Name;
    public abstract string TypeName { get; }
    public abstract JsonObject FetchJson();
    public virtual async Task<ComponentExecutionResult> ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
    {
        if (step.Action == "fetch_to_json")
        {
            var payload = await FetchDataAsync(token);
            return new(WorkflowData.From(nodeId, payload), $"Produced {payload["table"]!.AsArray().Count} row(s) in memory.");
        }
        return new(input.Copy(), await ExecuteActionAsync(step, token));
    }
    // Fetching produces a table. Persistence is an explicit workflow action.
    public virtual async Task<JsonObject> FetchDataAsync(CancellationToken token)
    {
        var payload = await Task.Run(() => JsonStore.ValidateTable(FetchJson()), token)
            .WaitAsync(OperationTimeout, token);
        token.ThrowIfCancellationRequested();
        return payload;
    }
    public virtual async Task<JsonArray> FetchPipelineInputAsync(WorkflowData input, CancellationToken token) =>
        ConnectorPipeline.InputRows(TypeName, await FetchDataAsync(token));
    public virtual bool RequiresManualResume(string action) => false;
    public virtual Task<string> ExecuteActionAsync(FlowStep step, CancellationToken token) =>
        throw new InvalidOperationException($"Connector '{Name}' does not support action '{step.Action}'.");
    public virtual TimeSpan OperationTimeout => TimeSpan.FromSeconds(60);
    internal Action<string>? LogSink { get; set; }
    internal void AttachLogger(Action<string> sink) => LogSink = sink;

}

public abstract class ConnectorBase<TSettings>(ConnectorInstance config) : ConnectorBase(config) where TSettings : ConnectorSettings
{
    protected TSettings Settings => Config.Settings as TSettings
        ?? throw new InvalidOperationException($"Connector '{Config.Name}' has invalid settings for type '{Config.ConnectorType}'.");
}
