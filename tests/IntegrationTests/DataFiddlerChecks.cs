using System.Text.Json.Nodes;
using IncoConnector;

internal static class DataFiddlerChecks
{
    public static async Task Run()
    {
        var connector = new JsonFiddlerConnector(new ConnectorInstance
        {
            Id = "fiddler",
            Name = "Remove empty columns",
            ConnectorType = "json_fiddler",
            Settings = new JsonFiddlerSettings
            {
                Operations = new() { new() { Type = "remove_empty_columns" } }
            }
        });
        var input = WorkflowData.From("source", JsonNode.Parse(
            """{"table":[{"Keep":1,"NullOnly":null,"BlankOnly":"","WhitespaceOnly":" \t","MixedCaseBlank":""},{"Keep":2,"NullOnly":null,"BlankOnly":null,"WhitespaceOnly":" ","MixedCaseBlank":"3"}]}""")!.AsObject());
        var result = await connector.ExecuteAsync(
            new FlowStep { Action = "fetch_to_json" }, "fiddler", input, CancellationToken.None);
        var records = result.Data.RequireSingle()["table"]!.AsArray();
        Check(records.Count == 2 &&
            records.All(row => row!.AsObject().Count == 2 && row["Keep"] is not null && row["MixedCaseBlank"] is not null),
            "Data Fiddler removes columns containing only null, empty, whitespace, or missing values");
        connector.Config.Settings = new JsonFiddlerSettings
        {
            InputPaths = new() { "legacy.json" },
            AppendColumns = new()
            {
                new() { SourceId = "left", InputColumn = "SKU", OutputColumn = "Product" },
                new() { SourceId = "right", InputColumn = "ItemCode", OutputColumn = "Product" },
                new() { SourceId = "right", InputColumn = "Quantity" }
            }
        };
        var inputs = new WorkflowData(new Dictionary<string, JsonObject>
        {
            ["left"] = JsonNode.Parse("""{"table":[{"SKU":"A","Ignore":1}]}""")!.AsObject(),
            ["right"] = JsonNode.Parse("""{"table":[{"ItemCode":"B","Quantity":2,"Ignore":3}]}""")!.AsObject()
        });
        result = await connector.ExecuteAsync(new FlowStep { Action = "fetch_to_json" }, "fiddler", inputs, CancellationToken.None);
        records = result.Data.RequireSingle()["table"]!.AsArray();
        Check(records.Count == 2 && records[0]!["Product"]!.GetValue<string>() == "A" &&
            records[0]!.AsObject().TryGetPropertyValue("Quantity", out var missingQuantity) && missingQuantity is null &&
            records[1]!["Product"]!.GetValue<string>() == "B" && records[1]!["Quantity"]!.GetValue<int>() == 2 &&
            records.All(row => !row!.AsObject().ContainsKey("Ignore")),
            "Data Fiddler appends only mapped columns and aligns matching output names across streams");
        result = await connector.ExecuteAsync(new FlowStep { Action = "fetch_to_json" }, "fiddler", input, CancellationToken.None);
        Check(result.Data.RequireSingle()["table"]!.AsArray()[0]!["Keep"] is not null,
            "Data Fiddler uses the single incoming stream without reading legacy file inputs");

        connector.Config.Settings = new JsonFiddlerSettings
        {
            MergeMode = "join", JoinType = "full", JoinLeftKey = "Code", JoinRightKey = "Code"
        };
        var joined = await connector.ExecuteAsync(new FlowStep { Action = "fetch_to_json" }, "fiddler",
            new WorkflowData(new Dictionary<string, JsonObject>
            {
                ["left"] = JsonNode.Parse("""{"table":[{"Code":"A","Total":1},{"Code":"B","Total":2}]}""")!.AsObject(),
                ["right"] = JsonNode.Parse("""{"table":[{"Code":"A","Total":5},{"Code":"C","Total":9}]}""")!.AsObject()
            }), CancellationToken.None);
        var joinedRows = joined.Data.RequireSingle()["table"]!.AsArray();
        Check(joinedRows.Count == 3 && joinedRows[0]!["Total_right"]!.GetValue<int>() == 5 &&
            joinedRows[1]!.AsObject().TryGetPropertyValue("Code_right", out var rightCode) && rightCode is null &&
            joinedRows[2]!.AsObject().TryGetPropertyValue("Code", out var leftCode) && leftCode is null &&
            joinedRows[2]!["Code_right"]!.GetValue<string>() == "C", "Full joins keep the same columns across matched and unmatched rows");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Console.WriteLine("PASS: " + message);
    }
}
