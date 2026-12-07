namespace IncoConnector;

public enum FieldKind { Text, Multiline, Integer, Boolean, File, Password }
public sealed record ConfigField(string Key, string Label, FieldKind Kind, bool Required = false, object? DefaultValue = null, string Placeholder = "", string FileFilter = "All files (*.*)|*.*");
public enum FlowDataBehavior { PassThrough, Source, Transform, Save, Merge }
public sealed record FlowAction(string Key, string Label, bool DefaultEnabled = true, FlowDataBehavior DataBehavior = FlowDataBehavior.PassThrough);
public sealed record FlowStepResult(FlowStep Step, string Status, string Message)
{
    public bool? GateOpen { get; init; }
    public bool? BranchResult { get; init; }
    public FlowNodeData? Data { get; init; }
}

public sealed class ConnectorInstance
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string ConnectorType { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public ConnectorSettings Settings { get; set; } = new AdxSettings();
    public ConnectorPipelineSettings? Pipeline { get; set; }
}

public sealed class ConnectorConfigFile
{
    public List<ConnectorInstance> Connectors { get; set; } = new();
}

public sealed class FlowStep
{
    public string Name { get; set; } = "Flow step";
    public string ConnectorType { get; set; } = "";
    public string ConnectorId { get; set; } = "";
    public string Action { get; set; } = "fetch_to_json";
    public bool Enabled { get; set; } = true;
    public string OutputPath { get; set; } = "";
    public string OutputMode { get; set; } = "auto";
    public FlowDataBehavior DataBehavior { get; set; } = FlowDataBehavior.PassThrough;
}

public sealed record FlowNodeData(string Behavior, int RowCount, string[] Sources, string Preview, bool PreviewTruncated);

public sealed class ConnectorFlow
{
    public string Name { get; set; } = "Untitled workflow";
    public List<FlowExecutionNode> ExecutionNodes { get; set; } = new();
}

public sealed class FlowExecutionNode
{
    public string NodeId { get; set; } = "";
    public string ConnectorId { get; set; } = "";
    public List<FlowDependency> Dependencies { get; set; } = new();
    public List<FlowStep> Steps { get; set; } = new();
}

public sealed class FlowDependency
{
    public string SourceNodeId { get; set; } = "";
    public string Condition { get; set; } = "always";
    public string Field { get; set; } = "";
    public string Value { get; set; } = "";
}
