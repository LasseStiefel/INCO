using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json;

namespace IncoConnector;

public sealed class DebugSettings : ConnectorSettings
{
    [JsonPropertyName("message")] public string Message { get; set; } = "Debug checkpoint reached.";
    [JsonPropertyName("pause_seconds")] public int PauseSeconds { get; set; } = 5;
}

public sealed class DebugConnector(ConnectorInstance config) : ConnectorBase<DebugSettings>(config)
{
    private const int MaximumDisplayedCharacters = 16000;
    public override string TypeName => "debug";
    public override bool RequiresManualResume(string action) => action == "debug_breakpoint";
    public override async Task<ComponentExecutionResult> ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
    {
        if (step.Action != "debug_print") return await base.ExecuteAsync(step, nodeId, input, token);
        token.ThrowIfCancellationRequested();
        var message = $"[Debug: {Name}] {Settings.Message}";
        var data = input.Inputs.Count switch
        {
            0 => "No incoming workflow data.",
            1 => input.Inputs.Values.Single().ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            _ => new JsonObject(input.Inputs.Select(pair => KeyValuePair.Create<string, JsonNode?>(
                pair.Key, pair.Value.DeepClone()))).ToJsonString(new JsonSerializerOptions { WriteIndented = true })
        };
        if (data.Length > MaximumDisplayedCharacters)
            data = data[..MaximumDisplayedCharacters] + "\n…data preview truncated";
        var output = $"{message}\nIncoming workflow data:\n{data}";
        Console.WriteLine(output);
        System.Diagnostics.Debug.WriteLine(output);
        return new(input.Copy(), output);
    }
    public override JsonObject FetchJson() => new()
    {
        ["table"] = new JsonArray(new JsonObject { ["message"] = Settings.Message })
    };

    public override async Task<string> ExecuteActionAsync(FlowStep step, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        switch (step.Action)
        {
            case "debug_print":
                var message = $"[Debug: {Name}] {Settings.Message}";
                Console.WriteLine(message);
                System.Diagnostics.Debug.WriteLine(message);
                return message;
            case "debug_pause":
                if (Settings.PauseSeconds is < 0 or > 86400)
                    throw new InvalidOperationException("Debug pause must be between 0 and 86400 seconds.");
                await Task.Delay(TimeSpan.FromSeconds(Settings.PauseSeconds), token);
                return $"Debug pause finished after {Settings.PauseSeconds} second(s).";
            default:
                return await base.ExecuteActionAsync(step, token);
        }
    }
}

public sealed class DebugConnectorDefinition : ConnectorDefinition<DebugSettings>
{
    public override ComponentCategory Category => ComponentCategory.System;
    public override string Type => "debug";
    public override string DisplayName => "Debug";
    public override string HelpText => "Print a message and snapshot of incoming workflow data to the run output, or pause this workflow branch. Stop run cancels the pause.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[]
    {
        new ConfigField("message", "Message", FieldKind.Multiline),
        new ConfigField("pause_seconds", "Pause duration (seconds, 0–86400)", FieldKind.Integer)
    };
    public override IReadOnlyList<FlowAction> Actions { get; } = new[]
    {
        new FlowAction("debug_print", "Print message", DataBehavior: FlowDataBehavior.PassThrough),
        new FlowAction("debug_pause", "Pause branch", false),
        new FlowAction("debug_breakpoint", "Manual breakpoint", false)
    };
    public override ConnectorBase Create(ConnectorInstance instance) => new DebugConnector(instance);
}
