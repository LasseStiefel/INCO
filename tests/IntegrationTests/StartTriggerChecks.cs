using SimBridge;
using SimBridge.Application;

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

    public static async Task RunAfterFailure(WorkflowDocument fixture, string workbook, string scratch)
    {
        var document = fixture.Copy();
        var excel = document.Components.Single(component => component.Type == "excel");
        var start = document.Components.Single(component => component.Type == "start");
        start.Settings.Remove("disable_recurring_on_error");
        var input = Path.Combine(scratch, "recurring-orders.xlsx");
        excel.Settings["file_path"] = input;
        document.Graph.Nodes.Single(node => node.Id == "save-node").Actions.Single().OutputPath = "recurring-orders.json";
        var repository = new WorkflowRepository(scratch, Path.Combine(scratch, "recurring-app-data"));
        var projectPath = Path.Combine(scratch, "recurring.inco");
        document = repository.SaveProject(document, projectPath).Document;
        var schedule = new StartSchedule();
        await using var runs = new RunCoordinator();
        var now = DateTimeOffset.UtcNow;
        var interval = (int)start.Settings["interval_minutes"]!;
        void Tick(int intervals)
        {
            var saved = repository.Get();
            schedule.Tick(saved, now.AddMinutes(interval * intervals), runs.IsRunning,
                nodeId => runs.Start(saved, nodeId, recurring: true,
                    onRecurringFailure: () => repository.DisableRecurringStartAfterFailure(nodeId)), message => throw new Exception(message));
        }
        async Task<RunSnapshot> FinishedRun()
        {
            for (var i = 0; i < 100 && runs.IsRunning; i++) await Task.Delay(50);
            Require(!runs.IsRunning, "Scheduled run releases the scheduler without user intervention");
            return runs.Get()!;
        }

        Tick(0);
        Tick(1);
        var failed = await FinishedRun();
        Require(failed.Status == "failed" && failed.Recurring && failed.NodeRetries.Count == 0 &&
            runs.History().Entries.Single().Error?.Contains("recurring-orders.xlsx") == true,
            "Scheduled connector error is recorded as a finished failure");

        File.Copy(workbook, input);
        schedule.Tick(document, now.AddMinutes(interval * 2).AddSeconds(-1), runs.IsRunning,
            _ => throw new Exception("Recurring Start ran before its next deadline"), message => throw new Exception(message));
        Tick(2);
        var recovered = await FinishedRun();
        Require(recovered.Id != failed.Id && recovered.Status == "completed" &&
            File.Exists(Path.Combine(scratch, "recurring-orders.json")),
            "Next scheduled trigger starts a fresh run and completes after the input becomes available");

        document.Components.Single(component => component.Type == "excel").Pipeline = null;
        document.Components.Single(component => component.Type == "start").Settings["disable_recurring_on_error"] = true;
        repository.Save(document);
        Tick(3);
        var unconfigured = await FinishedRun();
        Require(unconfigured.Status == "failed" && unconfigured.NodeRetries.Count == 0 &&
            runs.History().Entries.First().Error?.Contains("Save a schema on the Validation tab") == true,
            "Scheduled connectors with no saved schema fail with configuration guidance");
        Tick(4);
        Require(runs.Get()!.Id == unconfigured.Id && schedule.Deadlines().Count == 0 &&
            (bool)IncoProject.Parse(File.ReadAllText(projectPath)).Workflow.Components.Single(component => component.Type == "start").Settings["recurring"]! == false,
            "Opting out disables the next trigger and saves that change to the project");
        Console.WriteLine("PASS Scheduled runs honor the Start node's error policy");
    }

    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Reject(Action action, string message)
    {
        try { action(); } catch (InvalidOperationException) { return; }
        throw new Exception(message);
    }
}
