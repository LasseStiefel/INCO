using System.Text.Json.Serialization;
using System.Text.Json.Nodes;

namespace IncoConnector;

public sealed class DataCheckerSettings : ConnectorSettings
{
    [JsonPropertyName("input_schema_mode")] public string InputSchemaMode { get; set; } = "automatic";
    [JsonPropertyName("input_schema_json")] public string InputSchemaJson { get; set; } = "";
    [JsonPropertyName("input_schema_confirmed")] public bool InputSchemaConfirmed { get; set; }
    [JsonPropertyName("input_schema_columns")] public List<InputSchemaColumn> InputSchemaColumns { get; set; } = new();
    [JsonPropertyName("error_message")] public string ErrorMessage { get; set; } = "Data check failed.";
}

public sealed class InputSchemaColumn
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "string";
    [JsonPropertyName("required")] public bool Required { get; set; }
    [JsonPropertyName("nullable")] public bool Nullable { get; set; }
}

public sealed class DataSchemaMismatchException(string message) : InvalidOperationException(message);

public sealed class DataCheckerComponent(ConnectorInstance config) : ConnectorBase<DataCheckerSettings>(config)
{
    public override string TypeName => "data_checker";
    public override JsonObject FetchJson() => throw new InvalidOperationException("Data Checker requires incoming workflow records.");
    internal Action<ConnectorInstance>? SchemaProposalSink { get; set; }

    public override Task<ComponentExecutionResult> ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
    {
        if (step.Action != "check_data") return base.ExecuteAsync(step, nodeId, input, token);
        token.ThrowIfCancellationRequested();
        try
        {
            InputSchemaValidator.Validate(input.RequireSingle(), Settings, Name);
            return Task.FromResult(new ComponentExecutionResult(input.Copy(), "Incoming records passed the data check."));
        }
        catch (InvalidOperationException ex)
        {
            if (Settings.InputSchemaMode.Equals("automatic", StringComparison.OrdinalIgnoreCase) &&
                !Settings.InputSchemaConfirmed && !string.IsNullOrWhiteSpace(Settings.InputSchemaJson))
                SchemaProposalSink?.Invoke(Config);
            if (ex is DataSchemaMismatchException && !string.IsNullOrWhiteSpace(Settings.ErrorMessage))
                throw new InvalidOperationException($"{Settings.ErrorMessage.Trim()} {ex.Message}", ex);
            throw;
        }
    }
}

public sealed class DataCheckerDefinition : ConnectorDefinition<DataCheckerSettings>
{
    public override string Type => "data_checker";
    public override string DisplayName => "Data Checker";
    public override ComponentCategory Category => ComponentCategory.Tool;
    public override string EditorKind => "data_checker";
    public override string HelpText => "Validate incoming workflow records against a table or JSON Schema, then pass them through unchanged.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[]
    {
        new ConfigField("error_message", "Error message", FieldKind.Multiline, Placeholder: "Describe where this data check failed")
    };
    public override IReadOnlyList<FlowAction> Actions { get; } = new[]
    {
        new FlowAction("check_data", "Check data", DataBehavior: FlowDataBehavior.PassThrough)
    };
    public override ConnectorBase Create(ConnectorInstance instance) => new DataCheckerComponent(instance);
}
