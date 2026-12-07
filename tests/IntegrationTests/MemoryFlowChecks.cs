using System.Text.Json.Nodes;
using ClosedXML.Excel;
using IncoConnector;

internal static class MemoryFlowChecks
{
    public static async Task Run()
    {
        var reordered = JsonStore.ValidateTable(JsonNode.Parse(
            """{"table":[{"Code":"A","Total":null,"Ready":true},{"Ready":false,"Total":1,"Code":"B"},{"Code":"C","Total":2.5,"Ready":null}]}"""));
        Check(reordered["table"]!.AsArray().Count == 3 && JsonStore.ValidateTable(JsonNode.Parse("""{"table":[]}"""))["table"]!.AsArray().Count == 0,
            "tables allow reordered keys, null cells, JSON numbers and empty batches");
        foreach (var (json, diagnostic) in new (string, string)[]
        {
            ("""{"records":[]}""", "single 'table' array"),
            ("""{"table":[],"raw":[]}""", "single 'table' array"),
            ("""{"table":{"Code":"A"}}""", "single 'table' array"),
            ("""{"table":[null]}""", "row 1 must be a JSON object"),
            ("""{"table":[{"Code":"A"},{}]}""", "row 2 is missing column 'Code'"),
            ("""{"table":[{"Code":"A"},{"Code":"B","Total":1}]}""", "row 2 has unexpected column 'Total'"),
            ("""{"table":[{" ":null}]}""", "row 1 has an unnamed column"),
            ("""{"table":[{"Code":{"nested":true}}]}""", "column 'Code' must be a scalar value"),
            ("""{"table":[{"Code":[]}]}""", "column 'Code' must be a scalar value"),
            ("""{"table":[{"Code":null},{"Code":"A"},{"Code":1}]}""", "row 3, column 'Code' must be string")
        })
        {
            try { JsonStore.ValidateTable(JsonNode.Parse(json)); }
            catch (InvalidOperationException ex) when (ex.Message.Contains(diagnostic)) { continue; }
            throw new Exception($"Table validation should reject {json} with '{diagnostic}'.");
        }
        Console.WriteLine("PASS memory: table validation rejects invalid envelopes, shapes and column types");

        var bookPath = Path.Combine(AppPaths.BaseDirectory, "memory-orders.xlsx");
        using (var book = new XLWorkbook())
        {
            var sheet = book.AddWorksheet("Orders");
            sheet.Cell(1, 1).Value = "Order"; sheet.Cell(2, 1).Value = "A"; book.SaveAs(bookPath);
        }
        var config = new ConnectorConfigFile { Connectors = new()
        {
            Instance("source", "excel", new ExcelSettings { FilePath = bookPath, SheetName = "Orders" }),
            Instance("a", "json_fiddler", new JsonFiddlerSettings { Operations = new() { new() { Type = "set_value", Field = "Branch", Value = "A" } } }),
            Instance("b", "json_fiddler", new JsonFiddlerSettings { Operations = new() { new() { Type = "set_value", Field = "Branch", Value = "B" } } }),
            Instance("debug", "debug", new DebugSettings()),
            Instance("merge", "json_fiddler", new JsonFiddlerSettings()),
            Instance("gate", "gate", new GateSettings { Conditions = new() { new() { Mode = "row_count", Operator = "equals", Value = "2" } } }),
            Instance("save", "save_json", new SaveJsonSettings())
        } };
        var graph = new WorkflowGraph { Nodes = new()
        {
            Node("source", "fetch_to_json"), Node("a", "fetch_to_json"), Node("b", "fetch_to_json"),
            Node("debug", "debug_print"), Node("merge", "fetch_to_json"), Node("gate", "gate_check"), Node("save", "save_json")
        }, Connections = new()
        {
            Edge("source", "a"), Edge("source", "b"), Edge("a", "debug"), Edge("debug", "merge"),
            Edge("b", "merge"), Edge("merge", "gate"), Edge("gate", "save")
        } };
        graph.Nodes.Single(n => n.Id == "save").Actions[0].OutputPath = "memory-result.json";
        // Old output-path fields are inert outside Save JSON.
        graph.Nodes.Single(n => n.Id == "source").Actions[0].OutputPath = "must-not-exist.json";
        var before = Directory.GetFiles(AppPaths.BaseDirectory).ToHashSet();
        var results = await Execute(graph, config);
        Check(results.All(r => r.Status == "completed"), "source -> parallel transforms -> Debug -> merge -> Gate -> Save completes");
        var resultPath = Path.Combine(AppPaths.BaseDirectory, "memory-result.json");
        var rows = JsonStore.ReadJsonFile(resultPath)["table"]!.AsArray();
        Check(rows.Count == 2 && rows[0]!["Branch"]!.GetValue<string>() == "A" && rows[1]!["Branch"]!.GetValue<string>() == "B",
            "sibling mutations are isolated and merge ordering is stable");
        Check(Directory.GetFiles(AppPaths.BaseDirectory).Except(before).SequenceEqual(new[] { resultPath }), "only the explicit Save node writes an artifact");

        graph.Connections.Single(e => e.SourceNodeId == "source" && e.TargetNodeId == "b").Condition = "no_records";
        ((GateSettings)config.Connectors.Single(c => c.Id == "gate").Settings).Conditions[0].Value = "1";
        results = await Execute(graph, config);
        rows = JsonStore.ReadJsonFile(resultPath)["table"]!.AsArray();
        Check(results.Any(r => r.Step.ConnectorId == "b" && r.Status == "skipped") && rows.Count == 1 && rows[0]!["Branch"]!.GetValue<string>() == "A",
            "conditions use memory and inactive branches contribute no stale records on the next run");

        ((GateSettings)config.Connectors.Single(c => c.Id == "gate").Settings).Conditions[0].Value = "999";
        var previous = File.ReadAllText(resultPath);
        results = await Execute(graph, config);
        Check(results.Any(r => r.Step.ConnectorId == "save" && r.Status == "skipped") && File.ReadAllText(resultPath) == previous,
            "a closed gate prevents persistence");

        var payload = JsonNode.Parse("""{"table":[{"n":7,"ok":true,"empty":null}]}""")!.AsObject();
        var input = WorkflowData.From("left", payload);
        var saver = new SaveJsonConnector(Instance("typed", "save_json", new SaveJsonSettings()));
        var saved = await saver.ExecuteAsync(new FlowStep { Action = "save_json", OutputPath = "memory-types.json" }, "saved", input, default);
        Check(JsonNode.DeepEquals(payload, saved.Data.RequireSingle()) && JsonNode.DeepEquals(payload, JsonStore.ReadJsonFile(Path.Combine(AppPaths.BaseDirectory, "memory-types.json"))),
            "JSON types survive the input/output contract and saving");
        input.Inputs["left"]["table"]![0]!["n"] = 9;
        Check(saved.Data.RequireSingle()["table"]![0]!["n"]!.GetValue<int>() == 7, "returned records do not alias input buffers");
        var multiple = new WorkflowData(new[] { KeyValuePair.Create("left", payload), KeyValuePair.Create("right", payload) });
        try { multiple.RequireSingle(); throw new Exception("Ambiguous input was accepted"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains("Merge them with Data Fiddler"), "multiple inputs require an explicit merge"); }
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try { await saver.SaveAsync(payload, new FlowStep { OutputPath = "memory-cancelled.json" }, cancelled.Token); throw new Exception("Cancelled save succeeded"); }
        catch (OperationCanceledException) { Check(!File.Exists(Path.Combine(AppPaths.BaseDirectory, "memory-cancelled.json")), "cancelled saves leave no output or temporary files"); }
        Check(!Directory.EnumerateFiles(AppPaths.BaseDirectory, "*.tmp").Any(), "temporary save files are cleaned up");

        var schemaSettings = new DataCheckerSettings { InputSchemaMode = "custom", InputSchemaJson = """{"type":"object","required":["Missing"]}""", ErrorMessage = "Order payload from upstream API:" };
        try { await new DataCheckerComponent(Instance("schema", "data_checker", schemaSettings)).ExecuteAsync(new FlowStep { Action = "check_data" }, "schema", input, default); throw new Exception("Invalid input passed schema"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains(schemaSettings.ErrorMessage) && ex.Message.Contains("row 1"), "data checker reports its custom error with the failing row"); }
        var automatic = new DataCheckerSettings();
        var automaticConfig = new ConnectorConfigFile { Connectors = new() { config.Connectors[0], Instance("automatic", "data_checker", automatic) } };
        var automaticGraph = new WorkflowGraph { Nodes = new() { Node("source", "fetch_to_json"), Node("automatic", "check_data") }, Connections = new() { Edge("source", "automatic") } };
        var automaticFlow = new WorkflowGraphService().Compile(automaticGraph, automaticConfig, "Automatic schema");
        var proposed = false;
        var automaticRuntime = new ConnectorRuntime { SchemaProposalSink = _ => proposed = true };
        results = await new FlowExecutor(automaticRuntime).ExecuteAsync(automaticFlow, automaticConfig);
        Check(proposed && results.Last().Status == "failed" && automatic.InputSchemaJson.Contains("Order"), "automatic data checker schema proposals surface from in-memory inputs");
        automatic.InputSchemaConfirmed = true;
        results = await new FlowExecutor(automaticRuntime).ExecuteAsync(automaticFlow, automaticConfig);
        Check(results.All(r => r.Status == "completed"), "confirmed data checker schemas pass valid incoming records");
    }

    private static ConnectorInstance Instance(string id, string type, ConnectorSettings settings) => new() { Id = id, Name = id, ConnectorType = type, Settings = settings };
    private static WorkflowNode Node(string id, string action) => new() { Id = id, ConnectorId = id, Actions = new() { new() { Action = action, Enabled = true } } };
    private static WorkflowConnection Edge(string source, string target) => new() { SourceNodeId = source, TargetNodeId = target };
    private static Task<List<FlowStepResult>> Execute(WorkflowGraph graph, ConnectorConfigFile config) =>
        new FlowExecutor(new ConnectorRuntime()).ExecuteAsync(new WorkflowGraphService().Compile(graph, config, "Memory checks"), config);
    private static void Check(bool passed, string message) { if (!passed) throw new Exception("FAILED memory: " + message); Console.WriteLine("PASS memory: " + message); }
}
