using System.Text.Json;
using System.Text.Json.Nodes;

namespace IncoConnector.Application;

public sealed class WorkflowDocument
{
    public int Version { get; set; } = 1;
    public long Revision { get; set; }
    public string Name { get; set; } = "Untitled workflow";
    public List<ComponentInstance> Components { get; set; } = new();
    public List<string> DeclaredSystemVariables { get; set; } = [];
    public WorkflowGraph Graph { get; set; } = new();
    public WorkflowDocument Copy() => JsonSerializer.Deserialize<WorkflowDocument>(JsonSerializer.Serialize(this))!;
    public ConnectorConfigFile ToConfig() => new()
    {
        Connectors = Components.Select(c => new ConnectorInstance
        {
            Id = c.Id, Name = c.Name, ConnectorType = c.Type, Enabled = c.Enabled,
            Settings = ConnectorRegistry.GetDefinition(c.Type).ReadSettings(c.Settings), Pipeline = c.Pipeline
        }).ToList()
    };
}

public sealed class ComponentInstance
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string LastUpdate { get; set; } = "Never";
    public JsonObject Settings { get; set; } = new();
    public ConnectorPipelineSettings? Pipeline { get; set; }
}

public sealed record Diagnostic(string Message, string? NodeId = null, string? Field = null);
public sealed record SaveResult(WorkflowDocument Document, IReadOnlyList<Diagnostic> Diagnostics);
public sealed class RevisionConflictException() : Exception("This workflow changed elsewhere. Reload before saving.");
