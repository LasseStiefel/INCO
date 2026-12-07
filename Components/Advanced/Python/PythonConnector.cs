using System.Text.Json.Nodes;

namespace IncoConnector;

public sealed class PythonConnector(ConnectorInstance config) : ConnectorBase<PythonSettings>(config)
{
    private const string Runner = """
        import contextlib
        import json
        import sys

        request = json.load(sys.stdin)
        scope = {
            "input_table": request["input_table"],
            "input_sources": request["input_sources"],
            "output_table": None,
        }
        with contextlib.redirect_stdout(sys.stderr):
            exec(compile(request["script"], "<workflow script>", "exec"), scope)
        table = scope["output_table"]
        if table is None:
            table = scope["input_table"]
        print(json.dumps({"table": table}, allow_nan=False))
        """;

    public override string TypeName => "python";
    public override TimeSpan OperationTimeout => TimeSpan.FromSeconds(Math.Clamp(Settings.TimeoutSeconds, 1, 86400));
    public override JsonObject FetchJson() => FetchDataAsync(CancellationToken.None).GetAwaiter().GetResult();
    public override Task<JsonObject> FetchDataAsync(CancellationToken token) => RunAsync(new WorkflowData(), token);

    public override async Task<ComponentExecutionResult> ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
    {
        if (step.Action != "fetch_to_json") return await base.ExecuteAsync(step, nodeId, input, token);
        var payload = await RunAsync(input, token);
        return new(WorkflowData.From(nodeId, payload), $"Python produced {payload["table"]!.AsArray().Count} row(s) in memory.");
    }

    private async Task<JsonObject> RunAsync(WorkflowData input, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(Settings.Script)) throw new InvalidOperationException("Python script is empty.");
        if (Settings.TimeoutSeconds < 1) throw new InvalidOperationException("Python timeout must be at least one second.");

        var sources = new JsonObject();
        foreach (var (id, payload) in input.Inputs)
            sources[id] = payload.DeepClone();
        var selected = input.Inputs.Count == 1
            ? input.Inputs.Values.Single()["table"]!.DeepClone()
            : new JsonArray();
        var request = new JsonObject
        {
            ["script"] = Settings.Script,
            ["input_table"] = selected,
            ["input_sources"] = sources
        };

        if (!File.Exists(AppPaths.PythonExecutablePath)) throw new InvalidOperationException("The project Python environment is not set up. Open Python Environment and create the .venv.");
        return await PythonProcessRunner.RunAsync(AppPaths.PythonExecutablePath, Runner, request,
            Settings.TimeoutSeconds, token, message => LogSink?.Invoke($"{Name}: {message}"));
    }
}

public sealed class PythonConnectorDefinition : ConnectorDefinition<PythonSettings>
{
    public override ComponentCategory Category => ComponentCategory.Advanced;
    public override string Type => "python";
    public override string DisplayName => "Python";
    public override string HelpText => "Run a Python script on an incoming table. Use input_sources for multiple inputs and assign output_table to send rows onward. Print output appears in the run log.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[]
    {
        new ConfigField("script", "Python script", FieldKind.Multiline, true),
        new ConfigField("required_system_variables", "Required system variable names", FieldKind.Text, Placeholder: "ONE_NAME, ANOTHER_NAME"),
        new ConfigField("timeout_seconds", "Timeout (seconds)", FieldKind.Integer)
    };
    public override IReadOnlyList<FlowAction> Actions { get; } = new[]
    {
        new FlowAction("fetch_to_json", "Run Python", DataBehavior: FlowDataBehavior.Transform)
    };
    public override ConnectorBase Create(ConnectorInstance instance) => new PythonConnector(instance);
}
