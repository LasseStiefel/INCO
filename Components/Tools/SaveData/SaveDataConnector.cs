using System.IO;
using System.Text.Json.Nodes;

namespace IncoConnector;

public sealed class SaveJsonSettings : ConnectorSettings { }

public sealed class SaveJsonConnector(ConnectorInstance config) : ConnectorBase<SaveJsonSettings>(config)
{
    public override string TypeName => "save_json";
    public override JsonObject FetchJson() => throw new InvalidOperationException("Save Data requires workflow input.");
    public override async Task<ComponentExecutionResult> ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
    {
        if (step.Action != "save_json") return await base.ExecuteAsync(step, nodeId, input, token);
        var payload = await SaveAsync(input.RequireSingle(), step, token);
        return new(WorkflowData.From(nodeId, payload), $"Saved table to {step.OutputPath}.");
    }

    public async Task<JsonObject> SaveAsync(JsonObject input, FlowStep step, CancellationToken token)
    {
        var payload = JsonStore.ValidateTable(input);
        if (string.IsNullOrWhiteSpace(step.OutputPath)) throw new InvalidOperationException("Choose a Save Data output path.");
        var destination = JsonFiddlerConnector.ResolveDataFile(step.OutputPath);
        if (step.OutputMode is not ("auto" or "overwrite" or "create"))
            throw new InvalidOperationException("Choose create, overwrite, or auto for Save Data.");
        if (step.OutputMode == "create" && File.Exists(destination))
            throw new IOException($"JSON output already exists: {step.OutputPath}");
        if (step.OutputMode == "overwrite" && !File.Exists(destination))
            throw new FileNotFoundException($"Select an existing JSON file: {step.OutputPath}");
        if (step.OutputMode != "create" && File.Exists(destination))
            JsonStore.ValidateTable(JsonStore.ReadJsonFile(destination));
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, payload.ToJsonString(AppPaths.JsonOptions), token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, step.OutputMode != "create");
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return payload;
    }
}

public sealed class SaveJsonConnectorDefinition : ConnectorDefinition<SaveJsonSettings>
{
    public override string Type => "save_json";
    public override string DisplayName => "Save Data";
    public override ComponentCategory Category => ComponentCategory.Tool;
    public override string HelpText => "Save the incoming table as JSON for external programs and pass it onward.";
    public override string DefaultOutputPath => "saved_table.json";
    public override IReadOnlyList<ConfigField> Fields { get; } = Array.Empty<ConfigField>();
    public override IReadOnlyList<FlowAction> Actions { get; } = new[] { new FlowAction("save_json", "Save Data", DataBehavior: FlowDataBehavior.Save) };
    public override ConnectorBase Create(ConnectorInstance instance) => new SaveJsonConnector(instance);
}
