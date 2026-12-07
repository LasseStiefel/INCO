using System.Diagnostics;
using System.Text.Json;
using IncoConnector;
using IncoConnector.Application;

internal static class RunPollingChecks
{
    internal static async Task Run()
    {
        await using var coordinator = new RunCoordinator();
        var workflow = new WorkflowDocument { Name = "Polling measurement", Revision = 42 };
        AddStep("start", "start", "start_flow");
        for (var index = 0; index < 90; index++) AddStep($"step-{index}", "debug", "debug_print");
        AddStep("pause", "debug", "debug_pause");
        workflow.Components[^1].Settings["pause_seconds"] = 4;
        var started = coordinator.Start(workflow, recurring: true);
        RunSnapshot active = started;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!active.Events.Any(item => item.NodeId == "pause"))
        {
            await Task.Delay(20, deadline.Token);
            active = coordinator.Get()!;
        }

        var cursor = active.Events[^1].Sequence;
        var unchanged = coordinator.GetUpdate(started.Id, cursor, false)!;
        var lastDelta = coordinator.GetUpdate(started.Id, cursor - 1, false)!;
        Check(active.Status == "running" && active.Events.Count > 250 &&
            unchanged.Snapshot.Events.Count == 0 && lastDelta.Snapshot.Events.Single().Sequence == cursor &&
            coordinator.GetUpdate("different-run", cursor, false)!.Reset, "Active polling returns only the events after the cursor and can resynchronize");

        var fullBytes = JsonSerializer.SerializeToUtf8Bytes(active).Length;
        var deltaBytes = JsonSerializer.SerializeToUtf8Bytes(unchanged).Length;
        Console.WriteLine($"Polling measurement: {active.Events.Count} buffered events, {fullBytes:N0} bytes per full snapshot versus {deltaBytes:N0} bytes when no events changed.");
        Check(deltaBytes < fullBytes / 10, "Unchanged active polling reduces the payload by at least 90 percent");

        RunUpdate final;
        do
        {
            await Task.Delay(100, deadline.Token);
            final = coordinator.GetUpdate(started.Id, cursor, false)!;
        } while (final.Snapshot.Status == "running");
        var finalCursor = final.Snapshot.Events.LastOrDefault()?.Sequence ?? cursor;
        Check(coordinator.GetUpdate(started.Id, finalCursor, true) is null && final.Snapshot.Status == "completed",
            "Completed polling returns no payload after the final update");

        var shortWorkflow = new WorkflowDocument { Components = [workflow.Components[0]], Graph = new() { Nodes = [workflow.Graph.Nodes[0]] } };
        for (var index = 0; index < 21; index++)
        {
            coordinator.Start(shortWorkflow);
            while (coordinator.IsRunning) await Task.Delay(10, deadline.Token);
        }
        Check(coordinator.History().Entries.Length == 20 && coordinator.History().Entries.All(entry => entry.Id != started.Id),
            "Run history drops the oldest entries at its retention limit");

        void AddStep(string id, string type, string action)
        {
            workflow.Components.Add(new() { Id = id, Type = type, Name = id });
            if (workflow.Graph.Nodes.Count > 0)
                workflow.Graph.Connections.Add(new() { SourceNodeId = workflow.Graph.Nodes[^1].Id, TargetNodeId = id });
            workflow.Graph.Nodes.Add(new() { Id = id, ConnectorId = id, Actions = [new() { Action = action, Enabled = true }] });
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("FAILED: " + message);
        Console.WriteLine("PASS: " + message);
    }
}
