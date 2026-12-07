using System.Text.Json;
using System.Text.Json.Nodes;
using IncoConnector;
using IncoConnector.Application;

internal static class GateChecks
{
    public static async Task Run()
    {
        void Write(string name, string json) => File.WriteAllText(Path.Combine(AppPaths.BaseDirectory, name), json);
        Write("gate-a.json", """{"table":[{"SKU":"A","Qty":"10","Limit":8,"Ready":true,"Empty":"","Nothing":null},{"SKU":"B","Qty":"20","Limit":25,"Ready":false,"Empty":"","Nothing":null}]}""");
        Write("gate-b.json", """{"table":[{"Qty":"20","SKU":"B","Limit":25,"Ready":false,"Nothing":null,"Empty":""},{"Qty":"10","SKU":"A","Limit":8,"Ready":true,"Nothing":null,"Empty":""}]}""");
        Write("gate-empty.json", """{"table":[]}""");
        Write("gate-duplicates.json", """{"table":[{"x":1},{"x":1},{"x":2}]}""");
        Write("gate-other-duplicates.json", """{"table":[{"x":1},{"x":2},{"x":2}]}""");
        Write("gate-single.json", """{"table":[{"Qty":10,"SKU":"a"}]}""");
        var settings = new GateSettings();
        var condition = settings.Conditions[0];
        condition.LeftPath = "gate-a.json"; condition.LeftColumn = "Qty";
        condition.ValueType = "number"; condition.Value = "10";
        var instance = new ConnectorInstance { Id = "gate", Name = "Gate", ConnectorType = "gate", Settings = settings };
        var gate = new GateConnector(instance);
        Require(gate.Evaluate().Open, "Numeric strings equal numeric literals");
        condition.Operator = "greater_than"; condition.Value = "9";
        Require(gate.Evaluate().Open, "Greater than compares numerically");
        condition.Value = "10";
        Require(!gate.Evaluate().Open, "Strict boundary does not pass");
        condition.Operator = "greater_or_equal";
        Require(gate.Evaluate().Open, "Inclusive boundary passes");
        condition.Operator = "less_or_equal";
        Require(gate.Evaluate().Open, "Less than or equal boundary passes");
        condition.Operator = "less_than"; condition.Value = "11";
        Require(gate.Evaluate().Open, "Less than compares numerically");
        condition.Value = "not a number";
        Reject(() => gate.Evaluate(), "Invalid numeric literals fail");
        condition.Operator = "equals"; condition.ValueType = "text"; condition.LeftColumn = "SKU"; condition.Value = "a";
        Require(!gate.Evaluate().Open, "Text comparison defaults to case-sensitive");
        condition.CaseSensitive = false;
        Require(gate.Evaluate().Open, "Case-insensitive comparison is explicit");
        condition.Operator = "contains";
        Require(gate.Evaluate().Open, "Contains comparison works");
        condition.Operator = "starts_with";
        Require(gate.Evaluate().Open, "Starts with comparison works");
        condition.Operator = "ends_with";
        Require(gate.Evaluate().Open, "Ends with comparison works");
        condition.Operator = "not_contains"; condition.Value = "z";
        Require(gate.Evaluate().Open, "Does not contain comparison works");
        condition.LeftColumn = "Ready"; condition.ValueType = "boolean"; condition.Operator = "equals"; condition.Value = "true";
        Require(gate.Evaluate().Open, "Boolean comparison works");
        condition.LeftColumn = "Nothing"; condition.ValueType = "null";
        Require(gate.Evaluate().Open, "Null comparison works");
        condition.LeftColumn = "Empty";
        Require(!gate.Evaluate().Open, "Empty string is distinct from null");
        condition.Operator = "is_empty";
        Require(gate.Evaluate().Open, "Empty check accepts empty strings");
        condition.LeftColumn = "Absent";
        Reject(() => gate.Evaluate(), "Missing columns are errors, not empty values");
        condition.LeftColumn = "Qty"; condition.ValueType = "number"; condition.Operator = "greater_than";
        condition.RightSource = "data"; condition.RightPath = "gate-a.json"; condition.RightColumn = "Limit";
        Require(gate.Evaluate().Open, "Cell-to-cell comparisons work");
        condition.RightRow = 2;
        Require(!gate.Evaluate().Open, "Right row selection is respected");
        condition.LeftRow = 3;
        Reject(() => gate.Evaluate(), "Out-of-range rows fail");
        condition.LeftRow = 1; condition.Mode = "column";
        Require(!gate.Evaluate().Open, "All row-wise column comparisons must pass");
        condition.Match = "any";
        Require(gate.Evaluate().Open, "Any row-wise column comparison can pass");
        condition.Match = "none";
        Require(!gate.Evaluate().Open, "No rows mode detects matching rows");
        condition.RightSource = "literal"; condition.Value = "30";
        Require(gate.Evaluate().Open, "Column compared with fixed value");
        condition.LeftPath = "gate-empty.json";
        foreach (var mode in new[] { "all", "any", "none" }) { condition.Match = mode; Require(!gate.Evaluate().Open, "Empty columns never pass"); }
        condition.LeftPath = "gate-a.json"; condition.RightSource = "data"; condition.RightPath = "gate-single.json"; condition.RightColumn = "Qty";
        Require(!gate.Evaluate().Open, "Different column lengths close the gate");
        condition.Mode = "row"; condition.Operator = "equals"; condition.RightPath = "gate-b.json"; condition.RightRow = 2;
        Require(gate.Evaluate().Open, "Whole rows compare independently of property order");
        condition.Mode = "table"; condition.RightRow = 1;
        Require(!gate.Evaluate().Open, "Table comparison respects row order by default");
        condition.IgnoreRowOrder = true;
        Require(gate.Evaluate().Open, "Table comparison can ignore row order");
        condition.LeftPath = "gate-duplicates.json"; condition.RightPath = "gate-other-duplicates.json";
        Require(!gate.Evaluate().Open, "Unordered tables retain duplicate counts");
        condition.Operator = "not_equals";
        Require(gate.Evaluate().Open, "Table inequality works");
        condition.Mode = "row_count"; condition.Operator = "equals"; condition.LeftPath = "gate-a.json"; condition.RightPath = "gate-b.json";
        Require(gate.Evaluate().Open, "Table row counts can be compared");
        condition.RightSource = "literal"; condition.Value = "2";
        Require(gate.Evaluate().Open, "Row count can be compared with a literal");
        settings.Conditions.Add(new GateCondition { Mode = "row_count", LeftPath = "gate-empty.json", ValueType = "number", Value = "1" });
        Require(!gate.Evaluate().Open, "AND requires every condition");
        settings.Combine = "any";
        Require(gate.Evaluate().Open, "OR allows one matching condition");
        settings.Conditions[1].LeftPath = "missing.json";
        Reject(() => gate.Evaluate(), "OR does not conceal invalid data");
        settings.Conditions.RemoveAt(1); settings.Combine = "all";
        condition.LeftPath = "../outside.json";
        Reject(() => gate.Evaluate(), "Gate cannot read outside the project folder");
        condition.LeftPath = "gate-a.json";
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try { await gate.EvaluateAsync(cancelled.Token); throw new Exception("Expected cancellation"); } catch (OperationCanceledException) { }
        var roundTrip = (GateSettings)ConnectorRegistry.GetDefinition("gate").ReadSettings(ConnectorRegistry.GetDefinition("gate").WriteSettings(settings));
        Require(roundTrip.Conditions[0].LeftPath == condition.LeftPath && roundTrip.Conditions[0].Mode == "row_count", "Gate settings round-trip");

        var config = new ConnectorConfigFile { Connectors = new() { instance } };
        var graph = new WorkflowGraph();
        foreach (var id in new[] { "root", "gate", "child", "grandchild", "sibling", "merge" })
        {
            if (id != "gate") config.Connectors.Add(new() { Id = id, Name = id, ConnectorType = "debug", Settings = new DebugSettings() });
            graph.Nodes.Add(new() { Id = id, ConnectorId = id, Actions = new() { new() { Action = id == "gate" ? "gate_check" : "debug_print", Enabled = true } } });
        }
        foreach (var (source, target) in new[] { ("root", "gate"), ("gate", "child"), ("child", "grandchild"), ("root", "sibling"), ("grandchild", "merge"), ("sibling", "merge") })
            graph.Connections.Add(new() { SourceNodeId = source, TargetNodeId = target });
        var compiler = new WorkflowGraphService();
        var flow = compiler.Compile(graph, config, "Gate branches");
        condition.Value = "3";
        var events = new List<FlowExecutor.ConnectionResult>();
        var executor = new FlowExecutor(new ConnectorRuntime()); executor.ConnectionProgress += events.Add;
        var results = await executor.ExecuteAsync(flow, config);
        Require(results.Single(r => r.Step.ConnectorId == "gate") is { Status: "completed", GateOpen: false }, "Closed gate is a successful evaluation");
        Require(results.Where(r => r.Step.ConnectorId is "child" or "grandchild").All(r => r.Status == "skipped"), "Closed gate skips its downstream branch");
        Require(results.Where(r => r.Step.ConnectorId is "sibling" or "merge").All(r => r.Status == "completed"), "Independent branch and active merge still run");
        Require(events.Any(e => e.SourceNodeId == "gate" && e.Status == "skipped"), "Closed gate exposes skipped connections");
        condition.Value = "2";
        results = await executor.ExecuteAsync(flow, config);
        Require(results.All(r => r.Status == "completed") && results.Single(r => r.Step.ConnectorId == "gate").GateOpen == true, "Open gate runs downstream branch");
        condition.LeftPath = "missing.json";
        results = await executor.ExecuteAsync(flow, config);
        Require(results.Single(r => r.Step.ConnectorId == "gate").Status == "failed" && results.Single(r => r.Step.ConnectorId == "child").Status == "skipped", "Invalid input fails closed");
        graph.Nodes.Single(n => n.Id == "gate").Actions[0].Enabled = false;
        Reject(() => compiler.Compile(graph, config, "test"), "Disabled check action cannot silently bypass a gate");
        settings.Conditions.Clear();
        Reject(() => gate.Evaluate(), "Empty gates cannot open");
        Console.WriteLine("PASS Gate comparisons, validation, branch control and cancellation");

        var file = new GateCondition { Mode = "file_exists", Value = Path.GetRelativePath(AppPaths.ProjectDirectory, Path.Combine(AppPaths.BaseDirectory, "gate-a.json")) };
        config.Connectors.Add(new() { Id = "branch", Name = "Branch", ConnectorType = "branch", Settings = new GateSettings { Conditions = new() { file } } });
        var branchGraph = new WorkflowGraph
        {
            Nodes = new() { new() { Id = "branch", ConnectorId = "branch", Actions = new() { new() { Action = "branch_check", Enabled = true } } } },
            Connections = new()
            {
                new() { SourceNodeId = "branch", TargetNodeId = "child", Condition = "branch_true" },
                new() { SourceNodeId = "branch", TargetNodeId = "sibling", Condition = "branch_false" },
                new() { SourceNodeId = "child", TargetNodeId = "merge" },
                new() { SourceNodeId = "sibling", TargetNodeId = "merge" }
            }
        };
        branchGraph.Nodes.AddRange(graph.Nodes.Where(node => node.Id is "child" or "sibling" or "merge"));
        var branchFlow = compiler.Compile(branchGraph, config, "File exists");
        results = await executor.ExecuteAsync(branchFlow, config);
        Require(results.Single(r => r.Step.ConnectorId == "child").Status == "completed" &&
                results.Single(r => r.Step.ConnectorId == "sibling").Status == "skipped" &&
                results.Single(r => r.Step.ConnectorId == "merge").Status == "completed", "An existing file selects True and runs the merge");
        file.Value = "missing-branch-file.csv";
        results = await executor.ExecuteAsync(branchFlow, config);
        Require(results.Single(r => r.Step.ConnectorId == "branch") is { Status: "completed", GateOpen: null, BranchResult: false } &&
                results.Single(r => r.Step.ConnectorId == "child").Status == "skipped" &&
                results.Single(r => r.Step.ConnectorId == "sibling").Status == "completed" &&
                results.Single(r => r.Step.ConnectorId == "merge").Status == "completed", "A missing file selects False and runs the merge");
        Console.WriteLine("PASS Branch file existence routing");
    }
    private static void Require(bool passed, string message) { if (!passed) throw new Exception(message); }
    private static void Reject(Action action, string message)
    {
        try { action(); } catch (InvalidOperationException) { return; }
        throw new Exception(message);
    }
}
