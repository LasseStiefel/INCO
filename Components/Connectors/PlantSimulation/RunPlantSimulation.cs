using System.Text.Json.Nodes;

namespace IncoConnector;

public sealed class RunPlantSim(ConnectorInstance config) : ConnectorBase<RunPltSimSettings>(config)
{
    private const string Runner = """
        import json
        import sys
        import threading
        import time

        request = json.load(sys.stdin)
        settings = request["settings"]
        try:
            import pandas as pd
            import pythoncom
            from pyplantsim import Plantsim
        except ImportError as exc:
            raise RuntimeError("Install pyplantsim in the configured Python environment: pip install pyplantsim") from exc

        sim = Plantsim(version=settings["pltsim_version"], license=settings["pltsim_license"], visible=settings["pltsim_show_simulation"])

        finished = threading.Event()
        errors = []

        with sim:
            #sim.start()
            sim.load_model(settings["model_path"])
            if settings["event_controller_path"]:
                sim.set_event_controller(settings["event_controller_path"])

            if settings["send_input_data"]:
                for node_id, source in request["input_sources"].items():
                    table_path = source["table_path"]
                    if not table_path or not table_path.strip():
                        continue
                    rows = source["table"]
                    if not isinstance(rows, list):
                        raise ValueError(f"Incoming table from '{node_id}' must contain a row array.")
                    sim.set_table(table_path, pd.DataFrame.from_records(rows))

            sim.register_on_simulation_finished(finished.set)
            sim.register_on_simulation_error(errors.append)

            if settings["custom_sim_start_mode"]:
                sim.execute_sim_talk(settings["custom_sim_start_simtalk"])
            else:
                sim.run_simulation()

            if settings["custom_sim_end_mode"]:
                while not sim.get_value(settings["custom_sim_end_value_path"]):
                    pythoncom.PumpWaitingMessages()
                    if errors:
                        raise errors[0]
                    finished.wait(0.05)
                    finished.clear()
                if errors:
                    raise errors[0]
            else:
                while not finished.wait(0.05):
                    pythoncom.PumpWaitingMessages()
                    if errors:
                        raise errors[0]
                if errors:
                    raise errors[0]
            time.sleep(1)
            table = sim.get_table(settings["pltsim_data_table_return"])
            result = json.loads(table.to_json(orient="records", date_format="iso"))
        print(json.dumps({"table": result}, allow_nan=False))
        """;

    public override string TypeName => "runpltsim";
    public override TimeSpan OperationTimeout => TimeSpan.FromSeconds(Math.Max(1, Settings.SimulationTimeoutSeconds));
    public override JsonObject FetchJson() => FetchDataAsync(CancellationToken.None).GetAwaiter().GetResult();
    public override Task<JsonObject> FetchDataAsync(CancellationToken token) => RunAsync(new WorkflowData(), token);

    public override async Task<ComponentExecutionResult> ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
    {
        if (step.Action != "fetch_to_json") return await base.ExecuteAsync(step, nodeId, input, token);
        var payload = await RunAsync(input, token);
        return new(WorkflowData.From(nodeId, payload), $"Plant Simulation returned {payload["table"]!.AsArray().Count} row(s) in memory.");
    }

    public override async Task<JsonArray> FetchPipelineInputAsync(WorkflowData input, CancellationToken token) =>
        ConnectorPipeline.InputRows(TypeName, await RunPayloadAsync(input, token));

    private async Task<JsonObject> RunAsync(WorkflowData input, CancellationToken token) =>
        JsonStore.ValidateTable(await RunPayloadAsync(input, token));

    private async Task<JsonNode?> RunPayloadAsync(WorkflowData input, CancellationToken token)
    {
        ValidateSettings(Settings);
        var modelPath = AppPaths.Resolve(Settings.SimulationModelPath);
        if (!File.Exists(modelPath)) throw new FileNotFoundException($"Plant Simulation model not found: {modelPath}");
        var inputSources = new JsonObject();
        if (Settings.SendInputData)
        {
            var tables = Settings.PltsimInputTables ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var inputTablePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (sourceId, payload) in input.Inputs)
            {
                var tableConfigured = tables.Keys.Any(key => key.Equals(sourceId, StringComparison.OrdinalIgnoreCase));
                var tablePath = tableConfigured
                    ? tables.First(pair => pair.Key.Equals(sourceId, StringComparison.OrdinalIgnoreCase)).Value
                    : input.Inputs.Count == 1 ? Settings.PltsimDataTableWrite : "";
                if (!string.IsNullOrWhiteSpace(tablePath) && !inputTablePaths.Add(tablePath.Trim()))
                    throw new InvalidOperationException("Choose a different Plant Simulation DataTable for each incoming node.");
                inputSources[sourceId] = new JsonObject
                {
                    ["table_path"] = tablePath,
                    ["table"] = payload["table"]!.DeepClone()
                };
            }
        }
        var settings = ConnectorRegistry.GetDefinition(TypeName).WriteSettings(Settings);
        settings["model_path"] = modelPath;
        var request = new JsonObject { ["settings"] = settings, ["input_sources"] = inputSources };
        if (!File.Exists(AppPaths.PythonExecutablePath)) throw new InvalidOperationException("The project Python environment is not set up. Open Python Environment and create the .venv.");
        return await PythonProcessRunner.RunPayloadAsync(AppPaths.PythonExecutablePath, Runner, request,
            Settings.SimulationTimeoutSeconds, token, message => LogSink?.Invoke($"{Name}: {message}"));
    }

    public static void ValidateSettings(RunPltSimSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.SimulationModelPath)) throw new InvalidOperationException("Select a Plant Simulation model file.");
        if (string.IsNullOrWhiteSpace(settings.PltsimVersion)) throw new InvalidOperationException("Enter the Plant Simulation version.");
        if (string.IsNullOrWhiteSpace(settings.PltsimLicense)) throw new InvalidOperationException("Select a Plant Simulation license.");
        if (settings.CustomSimStartMode && string.IsNullOrWhiteSpace(settings.CustomSimStartSimtalk))
            throw new InvalidOperationException("Enter the custom start SimTalk code.");
        if (settings.CustomSimEndMode && string.IsNullOrWhiteSpace(settings.CustomSimEndValuePath))
            throw new InvalidOperationException("Enter the simulation completion value path.");
        if (string.IsNullOrWhiteSpace(settings.PltsimDataTableReturn))
            throw new InvalidOperationException("Enter the Plant Simulation output DataTable path.");
        if (settings.SimulationTimeoutSeconds < 1) throw new InvalidOperationException("Simulation timeout must be at least one second.");
    }
}

public sealed class RunPlantSimDefinition : ConnectorDefinition<RunPltSimSettings>
{
    public override ComponentCategory Category => ComponentCategory.Connector;
    public override string Type => "runpltsim";
    public override string DisplayName => "Run Plant Simulation";
    public override string EditorKind => "plant_simulation";
    public override string HelpText => "Open a Plant Simulation model, optionally write incoming records, run it, and return a DataTable as workflow records. Requires Siemens Plant Simulation and pyplantsim.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[]
    {
        new ConfigField("model_path", "Model path", FieldKind.File, true, FileFilter: "Plant Simulation models (*.spp)|*.spp|All files (*.*)|*.*"),
        new ConfigField("send_input_data", "Send incoming data to Plant Simulation", FieldKind.Boolean),
        new ConfigField("custom_sim_start_mode", "Custom simulation start", FieldKind.Boolean),
        new ConfigField("custom_sim_start_simtalk", "Start SimTalk code", FieldKind.Multiline),
        new ConfigField("custom_sim_end_mode", "Custom simulation end", FieldKind.Boolean),
        new ConfigField("custom_sim_end_value_path", "Completion value path", FieldKind.Text, Placeholder: "root.optimizationDone"),
        new ConfigField("pltsim_data_table_return", "Output DataTable path", FieldKind.Text, true, Placeholder: ".Models.Model.DataTable"),
        new ConfigField("pltsim_show_simulation", "Show simulation model during execution", FieldKind.Boolean),
        new ConfigField("pltsim_version", "Plant Simulation version", FieldKind.Text, true, Placeholder: "25.4"),
        new ConfigField("pltsim_license", "Plant Simulation license", FieldKind.Text, true, Placeholder: "Professional"),
        new ConfigField("event_controller_path", "EventController path", FieldKind.Text, Placeholder: ".Models.Model.EventController"),
        new ConfigField("simulation_timeout_seconds", "Simulation timeout (seconds)", FieldKind.Integer)
    };
    public override IReadOnlyList<FlowAction> Actions { get; } = new[]
    {
        new FlowAction("fetch_to_json", "Run simulation", DataBehavior: FlowDataBehavior.Transform)
    };
    public override ConnectorBase Create(ConnectorInstance instance) => new RunPlantSim(instance);
}
