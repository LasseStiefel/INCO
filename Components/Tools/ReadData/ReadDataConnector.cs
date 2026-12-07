using System.IO;
using System.Text.Json.Nodes;

namespace IncoConnector;

public sealed class ReadDataConnector(ConnectorInstance config) : ConnectorBase<ReadDataSettings>(config)
{
    public override string TypeName => "read_data";
    public override JsonObject FetchJson() => throw new InvalidOperationException("Read Data requires a workflow run.");

    public override async Task<ComponentExecutionResult> ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
    {
        if (step.Action != "read_data") return await base.ExecuteAsync(step, nodeId, input, token);
        var payload = JsonStore.ValidateTable(await ReadInputAsync(token));
        return new(WorkflowData.From(nodeId, payload), $"Read {payload["table"]!.AsArray().Count} row(s) from {Settings.InputPath}.");
    }

    public override async Task<JsonArray> FetchPipelineInputAsync(WorkflowData input, CancellationToken token)
    {
        var payload = await ReadInputAsync(token);
        return ConnectorPipeline.InputRows(TypeName, payload);
    }

    private async Task<JsonNode?> ReadInputAsync(CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(Settings.InputPath)) throw new InvalidOperationException("Choose a table file from the project folder.");

        var path = JsonFiddlerConnector.ResolveDataFile(Settings.InputPath);
        if (!File.Exists(path)) throw new FileNotFoundException($"Read Data file was not found: {Settings.InputPath}");
        var text = await File.ReadAllTextAsync(path, token).WaitAsync(OperationTimeout, token);
        token.ThrowIfCancellationRequested();
        return JsonNode.Parse(text);
    }
}

public sealed class ReadDataConnectorDefinition : ConnectorDefinition<ReadDataSettings>
{
    public override string Type => "read_data";
    public override string DisplayName => "Read Data";
    public override ComponentCategory Category => ComponentCategory.Tool;
    public override string EditorKind => "read_data";
    public override bool AcceptsData => false;
    public override string HelpText => "Read a saved table from the project folder and send it into the workflow.";
    public override IReadOnlyList<ConfigField> Fields => [new("input_path", "Source path", FieldKind.File, true)];
    public override IReadOnlyList<FlowAction> Actions { get; } = new[] { new FlowAction("read_data", "Read Data", DataBehavior: FlowDataBehavior.Source) };
    public override ConnectorBase Create(ConnectorInstance instance) => new ReadDataConnector(instance);
}
