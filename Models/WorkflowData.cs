using System.Text.Json.Nodes;

namespace IncoConnector;

/// <summary>Run-local data packages keyed by source. Copies isolate parallel branches.</summary>
public sealed class WorkflowData
{
    public IReadOnlyDictionary<string, JsonObject> Inputs { get; }
    public WorkflowData(IEnumerable<KeyValuePair<string, JsonObject>>? inputs = null) =>
        Inputs = (inputs ?? Array.Empty<KeyValuePair<string, JsonObject>>()).ToDictionary(
            p => p.Key, p => (JsonObject)JsonStore.ValidateTable(p.Value).DeepClone(), StringComparer.OrdinalIgnoreCase);
    public WorkflowData Copy() => new(Inputs);
    public static WorkflowData From(string nodeId, JsonObject payload) => new(new[] { KeyValuePair.Create(nodeId, payload) });
    public JsonObject RequireSingle()
    {
        if (Inputs.Count != 1) throw new InvalidOperationException(Inputs.Count == 0
            ? "This component requires incoming workflow data. Connect a data source."
            : "Multiple workflow inputs are available. Merge them with Data Fiddler before this component.");
        return (JsonObject)Inputs.Values.Single().DeepClone();
    }
}

public sealed record ComponentExecutionResult(WorkflowData Data, string Message, bool? GateOpen = null)
{
    public bool? BranchResult { get; init; }
}
