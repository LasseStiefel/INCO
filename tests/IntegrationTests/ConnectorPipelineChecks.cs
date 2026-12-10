using System.Text.Json.Nodes;
using SimBridge;

internal static class ConnectorPipelineChecks
{
    public static async Task Run()
    {
        var input = ConnectorPipeline.InputRows("api", JsonNode.Parse("""
            {"Response":{"Row":[{"SHOP_ORDER":"0017","QTY":"25","Weight":{"lb":2},"Note":null},{"SHOP_ORDER":"0018","QTY":"8","Weight":{"lb":4}}]}}
            """));
        var settings = new ConnectorPipelineSettings
        {
            SavedThrough = 4,
            Structure = new() { Path = "/0/Response/Row", FillMissing = true, KeepRaw = true },
            Types = new() { ["QTY"] = "integer" },
            Semantics = [
                new() { Column = "Weight", Output = "Weight kg", Language = "python", Script = "def convert(value):\n    return value['lb'] * 0.45359237", Type = "number" },
                new() { Column = "QTY", Output = "Quantity", Type = "integer" }
            ],
            Validation = new()
            {
                Columns = [new("SHOP_ORDER", "string", false), new("Quantity", "integer", false), new("Weight kg", "number", false), new("Note", "string", true)],
                Schema = "{}",
                AdvancedSchema = """{"properties":{"table":{"items":{"properties":{"Quantity":{"minimum":1}}}}}}"""
            }
        };
        var result = await ConnectorPipeline.EvaluateAsync("api", input, settings, 4, default, describe: true);
        Check(result.Preview.Valid && result.Table?["table"]?[0]?["SHOP_ORDER"]?.GetValue<string>() == "0017" &&
            result.Table?["table"]?[1]?["Quantity"]?.ToJsonString() == "8",
            $"Nested API sample becomes a validated table. {result.Preview.StageError} {result.Preview.ValidationError}");
        var standard = await ConnectorPipeline.EvaluateAsync("api", input, settings, 1, default, describe: true);
        Check(standard.Preview.Paths.Contains("/0/Response/Row") && standard.Preview.Standard!.Columns.Single(column => column.Name == "Weight").Nested &&
            standard.Preview.Raw is { } raw && !raw.Contains("SHOP_ORDER") && result.Table!.Count == 1,
            "The path is selectable, objects are visible before conversion, and the raw remainder stays outside the table.");
        settings.Validation.AdvancedSchema = """
            {
                "$schema": "https://json-schema.org/draft/2020-12/schema",
                "$defs": { "minimum/quantity": { "minimum": 10 } },
                "properties": { "table": { "items": { "properties": { "Quantity": { "$ref": "#/$defs/minimum~1quantity" } } } } }
            }
            """;
        result = await ConnectorPipeline.EvaluateAsync("api", input, settings, 4, default);
        Check(result.Table is null && result.Preview.ValidationError?.Contains("Row 2, column 'Quantity'") == true,
            $"A Draft 2020-12 schema resolves an escaped reference and identifies the failing row and column. {result.Preview.ValidationError}");

        var failures = new ConnectorPipelineSettings
        {
            SavedThrough = 4,
            Types = new() { ["mass"] = "integer" },
            Semantics = [new() { Column = "mass", Output = "kg", KeepSource = true, Language = "csharp",
                Script = "return value?.GetValue<double>() * 0.45359237;" }],
            Validation = new() { Columns = [new("mass", "string", false), new("kg", "string", false)], Schema = "{}" }
        };
        var invalidValues = ConnectorPipeline.InputRows("excel", JsonNode.Parse("""[{"mass":"unknown"},{"mass":"missing"}]"""));
        result = await ConnectorPipeline.EvaluateAsync("excel", invalidValues, failures, 4, default);
        Check(result.Preview.Valid && result.Preview.Semantics?.WarningCount == 4 && result.Table?["table"]?[0]?["kg"]?.GetValue<string>() == "unknown",
            $"Failed conversions preserve original values if validation can accept them. {result.Preview.StageError} {result.Preview.ValidationError}");
        failures.Types.Clear();
        failures.Structure.Language = "csharp";
        failures.Structure.Script = "return new JsonArray(new JsonObject { [\"mass\"] = 2 });";
        failures.Validation.Columns = [new("mass", "integer", false), new("kg", "number", false)];
        result = await ConnectorPipeline.EvaluateAsync("excel", invalidValues, failures, 4, default);
        Check(result.Preview.Valid && Math.Abs(result.Table!["table"]![0]!["kg"]!.GetValue<double>() - 0.90718474) < 0.000001,
            $"C# can shape a payload and derive a typed column. {result.Preview.StageError} {result.Preview.ValidationError}");

        var projectFolder = AppPaths.BaseDirectory;
        var badFile = Path.Combine(projectFolder, "connector-bad.json");
        var independentFile = Path.Combine(projectFolder, "connector-independent.json");
        File.WriteAllText(badFile, """{"table":[{"Order":"bad"}]}""");
        var validation = new ConnectorPipelineSettings
        {
            SavedThrough = 4,
            Validation = new() { Columns = [new("Order", "integer", false)], Schema = "{}" }
        };
        var config = new ConnectorConfigFile
        {
            Connectors =
            [
                new() { Id = "checked", Name = "Checked input", ConnectorType = "read_data", Pipeline = validation,
                    Settings = new ReadDataSettings { InputPath = "connector-bad.json" } },
                new() { Id = "pause", Name = "Independent pause", ConnectorType = "debug", Settings = new DebugSettings { PauseSeconds = 1 } },
                new() { Id = "write", Name = "Independent effect", ConnectorType = "read_data",
                    Settings = new ReadDataSettings { InputPath = "connector-bad.json" } },
                new() { Id = "save", Name = "Independent write", ConnectorType = "save_json", Settings = new SaveJsonSettings() }
            ]
        };
        FlowExecutionNode Node(string id, FlowStep step, params string[] parents) => new()
        {
            NodeId = id,
            ConnectorId = step.ConnectorId,
            Steps = [step],
            Dependencies = parents.Select(parent => new FlowDependency { SourceNodeId = parent }).ToList()
        };
        var flow = new ConnectorFlow
        {
            ExecutionNodes = [
                Node("check-node", new() { ConnectorId = "checked", Action = "read_data", DataBehavior = FlowDataBehavior.Source }),
                Node("pause-node", new() { ConnectorId = "pause", Action = "debug_pause" }),
                Node("source-node", new() { ConnectorId = "write", Action = "read_data", DataBehavior = FlowDataBehavior.Source }, "pause-node"),
                Node("save-node", new() { ConnectorId = "save", Action = "save_json", OutputPath = "connector-independent.json" }, "source-node")
            ]
        };
        var runtime = new FlowExecutor(new ConnectorRuntime());
        var run = await runtime.ExecuteAsync(flow, config);
        Check(run.Any(step => step.Step.ConnectorId == "checked" && step.Status == "failed") && !File.Exists(independentFile),
            "A validation error cancels independent work by default.");
        validation.Validation.BlockWorkflow = false;
        run = await runtime.ExecuteAsync(flow, config);
        Check(run.Any(step => step.Step.ConnectorId == "save" && step.Status == "completed") && File.Exists(independentFile),
            "An independent branch finishes with workflow blocking disabled.");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new Exception("FAILED connector pipeline: " + message);
        Console.WriteLine("PASS connector pipeline: " + message);
    }
}
