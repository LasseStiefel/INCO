using System.Text.Json.Nodes;
using IncoConnector;

internal static class PythonChecks
{
    public static async Task Run()
    {
        var definition = ConnectorRegistry.GetDefinition("python");
        Check(definition.Category == ComponentCategory.Advanced && definition.Fields.Any(field => field.Key == "script" && field.Kind == FieldKind.Multiline), "Python appears under Advanced and exposes a script field");
        Check(((PythonSettings)definition.CreateDefaultSettings()).Script.Contains("input_table") && ((PythonSettings)definition.CreateDefaultSettings()).Script.Contains("output_table"), "Python starts with input and output example code");
        var settings = new PythonSettings
        {
            Script = "print('running')\noutput_table = [{'number': row['number'] * 2} for row in input_table]"
        };
        var connector = new PythonConnector(new ConnectorInstance
        {
            Name = "Python test", ConnectorType = "python", Settings = settings
        });
        var input = WorkflowData.From("source", JsonNode.Parse("{\"table\":[{\"number\":3}]} ")!.AsObject());
        var result = await connector.ExecuteAsync(new FlowStep { Action = "fetch_to_json" }, "python-node", input, CancellationToken.None);
        Check(result.Data.RequireSingle()["table"]![0]!["number"]!.GetValue<int>() == 6, "Python transforms incoming records");

        settings.Script = "output_table = [{'sources': len(input_sources), 'selected': len(input_table)}]";
        var branches = new WorkflowData(new[]
        {
            KeyValuePair.Create("a", JsonNode.Parse("{\"table\":[{}]}")!.AsObject()),
            KeyValuePair.Create("b", JsonNode.Parse("{\"table\":[{}]}")!.AsObject())
        });
        var combined = await connector.ExecuteAsync(new FlowStep { Action = "fetch_to_json" }, "python-node", branches, CancellationToken.None);
        Check(combined.Data.RequireSingle()["table"]![0]!["sources"]!.GetValue<int>() == 2, "Python receives named branch inputs");

        settings.Script = "print('side effect only')";
        var passThrough = await connector.ExecuteAsync(new FlowStep { Action = "fetch_to_json" }, "python-node", input, CancellationToken.None);
        Check(passThrough.Data.RequireSingle()["table"]![0]!["number"]!.GetValue<int>() == 3,
            "Python passes incoming records through when output_table is unset");
        var noInput = await connector.ExecuteAsync(new FlowStep { Action = "fetch_to_json" }, "python-node", new WorkflowData(), CancellationToken.None);
        Check(noInput.Data.RequireSingle()["table"]!.AsArray().Count == 0,
            "Python runs without input or output records");

        settings.Script = "raise RuntimeError('script error')";
        try { await connector.FetchDataAsync(CancellationToken.None); throw new Exception("Python error was ignored"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains("script error"), "Python errors reach workflow failures"); }

        settings.Script = "import time\ntime.sleep(3)\noutput_table = []";
        settings.TimeoutSeconds = 1;
        try { await connector.FetchDataAsync(CancellationToken.None); throw new Exception("Python timeout was ignored"); }
        catch (TimeoutException) { Console.WriteLine("PASS: Python timeout stops a long running script"); }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Console.WriteLine("PASS: " + message);
    }
}
