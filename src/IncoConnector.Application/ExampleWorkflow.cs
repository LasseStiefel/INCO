namespace IncoConnector.Application;

internal static class ExampleWorkflow
{
    internal static WorkflowDocument Create(string workspace)
    {
        var folder = "examples/orders-" + Guid.NewGuid().ToString("N")[..8];
        var input = folder + "/input.json";
        var file = AppPaths.Resolve(input, workspace);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
        using (var writer = new StreamWriter(stream))
            writer.WriteLine("""
                {
                  "table": [
                    { "Order": "A101", "Product": "Bracket", "Quantity": 4 },
                    { "Order": "A102", "Product": "Spacer", "Quantity": 7 },
                    { "Order": "A103", "Product": "Housing", "Quantity": 2 }
                  ]
                }
                """);

        return new WorkflowDocument
        {
            Name = "Copy sample orders",
            Components = [
                new() { Id = "example-start", Type = "start", Name = "Start" },
                new()
                {
                    Id = "example-read", Type = "read_data", Name = "Read sample orders",
                    Settings = new() { ["input_path"] = input },
                    Pipeline = new()
                    {
                        SavedThrough = 4,
                        Validation = new()
                        {
                            Columns = [new("Order", "string", false), new("Product", "string", false), new("Quantity", "integer", false)],
                            Schema = "{}"
                        }
                    }
                },
                new() { Id = "example-save", Type = "save_json", Name = "Save a copy" }
            ],
            Graph = new()
            {
                Nodes = [
                    new() { Id = "example-start", ConnectorId = "example-start", Actions = [new() { Action = "start_flow", Enabled = true }] },
                    new() { Id = "example-read", ConnectorId = "example-read", X = 340, Actions = [new() { Action = "read_data", Enabled = true }] },
                    new() { Id = "example-save", ConnectorId = "example-save", X = 680, Actions = [
                        new() { Action = "save_json", Enabled = true, OutputPath = folder + "/output.json" }
                    ] }
                ],
                Connections = [
                    new() { SourceNodeId = "example-start", TargetNodeId = "example-read" },
                    new() { SourceNodeId = "example-read", TargetNodeId = "example-save" }
                ]
            }
        };
    }
}
