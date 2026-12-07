using IncoConnector;
using IncoConnector.Application;

internal static class StartTriggerChecks
{
    public static async Task Run()
    {
        var document = new WorkflowDocument();
        foreach (var id in new[] { "start-a", "start-b", "a", "b", "merge" })
        {
            var type = id.StartsWith("start") ? "start" : "debug";
            var definition = ConnectorRegistry.GetDefinition(type);
            document.Components.Add(new() { Id = id, Name = id, Type = type, Settings = definition.WriteSettings(definition.CreateDefaultSettings()) });
            document.Graph.Nodes.Add(new() { Id = id, ConnectorId = id, Actions = new() { new() { Action = type == "start" ? "start_flow" : "debug_print", Enabled = true } } });
        }
        foreach (var (source, target) in new[] { ("start-a", "a"), ("start-b", "b"), ("a", "merge"), ("b", "merge") })
            document.Graph.Connections.Add(new() { SourceNodeId = source, TargetNodeId = target });
        var selected = StartTriggers.Select(document, "start-a");
        Require(selected.Graph.Nodes.Select(n => n.Id).SequenceEqual(new[] { "start-a", "a", "merge" }), "Start selects only reachable nodes");
        Require(selected.Graph.Connections.Count == 2, "Shared merges wait only for the triggered branch");
        Reject(() => StartTriggers.Select(document, null), "Multiple Starts require explicit selection");
        var noStart = selected.Copy();
        noStart.Components.RemoveAll(c => c.Type == "start");
        noStart.Graph.Nodes.RemoveAll(n => n.Id == "start-a");
        noStart.Graph.Connections.RemoveAll(e => e.SourceNodeId == "start-a");
        Reject(() => StartTriggers.Select(noStart, null), "Workflow runs require a Start");
        var compiler = new WorkflowGraphService();
        var invalid = document.Copy();
        invalid.Graph.Connections.Add(new() { SourceNodeId = "a", TargetNodeId = "start-b" });
        Reject(() => compiler.Compile(invalid.Graph, invalid.ToConfig(), "test", true), "Start rejects incoming edges");
        invalid = document.Copy(); invalid.Graph.Connections.RemoveAll(e => e.TargetNodeId == "b");
        Reject(() => compiler.Compile(invalid.Graph, invalid.ToConfig(), "test", true), "Ordinary disconnected roots rejected");
        invalid = document.Copy(); invalid.Components[0].Settings["interval_minutes"] = 0;
        Reject(() => compiler.Compile(invalid.Graph, invalid.ToConfig(), "test", true), "Invalid intervals rejected");
        invalid = document.Copy(); invalid.Components[0].Enabled = false;
        Reject(() => StartTriggers.Select(invalid, "start-a"), "Disabled Start cannot run");
        await using var runs = new RunCoordinator();
        runs.Start(document, "start-a");
        for (var i = 0; i < 100 && runs.IsRunning; i++) await Task.Delay(10);
        Require(runs.Get()!.Status == "completed" && runs.Get()!.Events.Where(e => e.Action is not null).All(e => e.NodeId is "start-a" or "a" or "merge"), "Start branch executes without executing other triggers");
        var schedule = new StartSchedule();
        document.Components[0].Settings["recurring"] = true;
        document.Components[1].Settings["recurring"] = true;
        document.Components[1].Settings["interval_minutes"] = 20;
        var now = DateTimeOffset.UtcNow;
        var fired = new List<string>();
        void Tick(int minutes, bool busy = false) => schedule.Tick(document, now.AddMinutes(minutes), busy, fired.Add, message => throw new Exception(message));
        Tick(0); Tick(9); Require(fired.Count == 0, "Schedules wait for first interval");
        Tick(10, true); Require(fired.Count == 0, "Busy run delays trigger");
        Tick(11); Require(fired.SequenceEqual(new[] { "start-a" }), "Due Start runs when idle");
        Tick(20); Require(fired.Last() == "start-b", "Independent intervals supported");
        document.Components[0].Settings["recurring"] = false;
        Tick(21); Require(fired.Count == 2, "Disabling recurrence removes deadline");
        document.Components[1].Settings["interval_minutes"] = 5;
        Tick(22); Tick(26); Require(fired.Count == 2, "Changed interval resets deadline");
        Tick(27); Require(fired.Count == 3, "Changed interval fires");
        Tick(100); Tick(100); Require(fired.Count == 4, "Missed intervals do not accumulate");
        document.Graph.Nodes.RemoveAll(n => n.Id == "start-b");
        Tick(110); Require(fired.Count == 4, "Deleted Start stops scheduling");
        Console.WriteLine("PASS Start branch and scheduling checks");
    }
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Reject(Action action, string message)
    {
        try { action(); } catch (InvalidOperationException) { return; }
        throw new Exception(message);
    }
}
