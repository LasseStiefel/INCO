using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SimBridge;

public sealed class StartSettings : ConnectorSettings
{
    [JsonPropertyName("recurring")] public bool Recurring { get; set; }
    [JsonPropertyName("interval_minutes")] public int IntervalMinutes { get; set; } = 10;
    [JsonPropertyName("disable_recurring_on_error")] public bool DisableRecurringOnError { get; set; }
}

public sealed class StartConnector(ConnectorInstance config) : ConnectorBase<StartSettings>(config)
{
    public override string TypeName => "start";
    public override JsonObject FetchJson() => new() { ["table"] = new JsonArray() };
    public override Task<string> ExecuteActionAsync(FlowStep step, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return step.Action == "start_flow" ? Task.FromResult("Flow started.") : base.ExecuteActionAsync(step, token);
    }
}

public sealed class StartConnectorDefinition : ConnectorDefinition<StartSettings>
{
    public override bool AcceptsData => false;
    public override bool ProducesData => false;
    public override ComponentCategory Category => ComponentCategory.System;
    public override string Type => "start";
    public override string DisplayName => "Start";
    public override string HelpText => "Start this connected flow manually, or repeat on a saved interval while the local runtime is open. Each Start node has its own trigger. Busy runs delay recurring starts; missed intervals are not replayed.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[]
    {
        new ConfigField("recurring", "Enable recurring starts", FieldKind.Boolean),
        new ConfigField("interval_minutes", "Repeat every (minutes, 1–525600)", FieldKind.Integer),
        new ConfigField("disable_recurring_on_error", "Disable recurring starts after an error", FieldKind.Boolean)
    };
    public override IReadOnlyList<FlowAction> Actions { get; } = new[] { new FlowAction("start_flow", "Start flow") };
    public override ConnectorBase Create(ConnectorInstance instance) => new StartConnector(instance);
}
