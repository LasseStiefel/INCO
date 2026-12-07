namespace IncoConnector.Application;

public static class StartTriggers
{
    public static WorkflowDocument Select(WorkflowDocument document, string? nodeId)
    {
        var snapshot = document.Copy();
        var starts = snapshot.Graph.Nodes.Where(n => snapshot.Components.Any(c => c.Id == n.ConnectorId && c.Type == "start" && c.Enabled)).ToList();
        if (nodeId is null)
        {
            if (starts.Count != 1) throw new InvalidOperationException("Choose a Start node to start this flow.");
            nodeId = starts[0].Id;
        }
        var node = snapshot.Graph.Nodes.SingleOrDefault(n => n.Id == nodeId) ?? throw new InvalidOperationException("Node not found.");
        var component = snapshot.Components.Single(c => c.Id == node.ConnectorId);
        if (!component.Enabled) throw new InvalidOperationException("Enable this node before running.");
        var included = new HashSet<string> { nodeId };
        if (component.Type == "start")
        {
            // Validate the full graph before selecting a branch, so selection cannot hide cycles or invalid roots.
            new WorkflowGraphService().Compile(snapshot.Graph, snapshot.ToConfig(), snapshot.Name, true);
            var pending = new Queue<string>(included);
            while (pending.TryDequeue(out var source))
                foreach (var edge in snapshot.Graph.Connections.Where(e => e.SourceNodeId == source))
                {
                    var target = snapshot.Graph.Nodes.Single(n => n.Id == edge.TargetNodeId);
                    if (snapshot.Components.Any(c => c.Id == target.ConnectorId && c.Enabled) && included.Add(target.Id)) pending.Enqueue(target.Id);
                }
        }
        snapshot.Graph.Nodes.RemoveAll(n => !included.Contains(n.Id));
        snapshot.Graph.Connections.RemoveAll(e => !included.Contains(e.SourceNodeId) || !included.Contains(e.TargetNodeId));
        snapshot.Components.RemoveAll(c => !snapshot.Graph.Nodes.Any(n => n.ConnectorId == c.Id));
        return snapshot;
    }
}

// The host calls Tick under the same lock as save/manual run. Deadlines are based on saved settings.
public sealed class StartSchedule
{
    private readonly object gate = new();
    private readonly Dictionary<string, (int Minutes, DateTimeOffset Due)> deadlines = new();
    public IReadOnlyDictionary<string, DateTimeOffset> Deadlines()
    {
        lock (gate) return deadlines.ToDictionary(item => item.Key, item => item.Value.Due);
    }
    public void Tick(WorkflowDocument document, DateTimeOffset now, bool busy, Action<string> start, Action<string> failed)
    {
        lock (gate)
        {
        var active = document.Graph.Nodes.Select(n => (Node: n, Component: document.Components.SingleOrDefault(c => c.Id == n.ConnectorId)))
            .Where(x => x.Component is { Enabled: true, Type: "start" })
            .Select(x => (x.Node.Id, Settings: (StartSettings)ConnectorRegistry.GetDefinition("start").ReadSettings(x.Component!.Settings)))
            .Where(x => x.Settings.Recurring && x.Settings.IntervalMinutes is >= 1 and <= 525600).ToList();
        foreach (var id in deadlines.Keys.Except(active.Select(x => x.Id)).ToArray()) deadlines.Remove(id);
        foreach (var item in active)
        {
            var minutes = item.Settings.IntervalMinutes;
            if (!deadlines.TryGetValue(item.Id, out var deadline) || deadline.Minutes != minutes)
                deadlines[item.Id] = (minutes, now.AddMinutes(minutes));
        }
        if (busy) return;
        var due = deadlines.Where(x => x.Value.Due <= now).OrderBy(x => x.Value.Due).FirstOrDefault();
        if (due.Key is null) return;
        deadlines[due.Key] = (due.Value.Minutes, now.AddMinutes(due.Value.Minutes));
        try { start(due.Key); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Text.Json.JsonException) { failed($"Recurring Start '{due.Key}' failed: {ex.Message}"); }
        }
    }
}
