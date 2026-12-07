using System.Text.Json;
using System.Text.Json.Nodes;

namespace IncoConnector;

public enum ComponentCategory { Connector, System, Tool, Advanced }

public interface IConnectorDefinition
{
    string Type { get; }
    string DisplayName { get; }
    ComponentCategory Category { get; }
    string HelpText { get; }
    string EditorKind { get; }
    string DefaultOutputPath { get; }
    bool AcceptsData { get; }
    bool ProducesData { get; }
    IReadOnlyList<ConfigField> Fields { get; }
    IReadOnlyList<FlowAction> Actions { get; }
    ConnectorSettings CreateDefaultSettings();
    ConnectorSettings ReadSettings(JsonObject? metadata);
    JsonObject WriteSettings(ConnectorSettings settings);
    ConnectorBase Create(ConnectorInstance instance);
}

public abstract class ConnectorDefinition<TSettings> : IConnectorDefinition where TSettings : ConnectorSettings, new()
{
    public abstract string Type { get; }
    public abstract string DisplayName { get; }
    public virtual ComponentCategory Category => ComponentCategory.Connector;
    public abstract string HelpText { get; }
    public virtual string EditorKind => "schema";
    public virtual string DefaultOutputPath => "";
    public virtual bool AcceptsData => true;
    public virtual bool ProducesData => true;
    public abstract IReadOnlyList<ConfigField> Fields { get; }
    public virtual IReadOnlyList<FlowAction> Actions { get; } = new[] { new FlowAction("fetch_to_json", "Fetch table", DataBehavior: FlowDataBehavior.Source) };
    public ConnectorSettings CreateDefaultSettings() => new TSettings();
    public ConnectorSettings ReadSettings(JsonObject? metadata) => metadata?.Deserialize<TSettings>(AppPaths.SerializerOptions) ?? new TSettings();
    public JsonObject WriteSettings(ConnectorSettings settings) => JsonSerializer.SerializeToNode((TSettings)settings, AppPaths.SerializerOptions)?.AsObject() ?? new JsonObject();
    public abstract ConnectorBase Create(ConnectorInstance instance);
}
