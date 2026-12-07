namespace IncoConnector;

public sealed class WorkflowGraph
{
    public int Version { get; set; } = 2;
    public List<WorkflowNode> Nodes { get; set; } = new();
    public List<WorkflowConnection> Connections { get; set; } = new();
}

public sealed class WorkflowNode
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ConnectorId { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public List<WorkflowNodeAction> Actions { get; set; } = new();
}

public sealed class WorkflowNodeAction
{
    public string Action { get; set; } = "";
    public bool Enabled { get; set; }
    public string OutputPath { get; set; } = "";
    public string OutputMode { get; set; } = "auto";
}

public sealed class WorkflowConnection
{
    public string SourceNodeId { get; set; } = "";
    public string TargetNodeId { get; set; } = "";
    public string Condition { get; set; } = "always";
    public string Field { get; set; } = "";
    public string Value { get; set; } = "";
}
