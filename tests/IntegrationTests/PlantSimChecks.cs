using System.Text.Json.Nodes;
using SimBridge;

internal static class PlantSimChecks
{
    public static async Task Run()
    {
        var definition = ConnectorRegistry.GetDefinition("runpltsim");
        Check(definition.EditorKind == "plant_simulation" && definition.Actions.Single().DataBehavior == FlowDataBehavior.Transform,
            "Plant Simulation uses its editor and transforms workflow data");
        var folder = Path.Combine(Path.GetTempPath(), "simbridge-plantsim-fake-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "pyplantsim"));
        var model = Path.Combine(folder, "model.spp");
        File.WriteAllText(model, "fixture");
        File.WriteAllText(Path.Combine(folder, "pythoncom.py"), "def PumpWaitingMessages(): pass\n");
        File.WriteAllText(Path.Combine(folder, "pandas.py"), """
            import json
            class DataFrame:
                def __init__(self, records): self.records = records
                @classmethod
                def from_records(cls, records): return cls(records)
                def to_json(self, orient, date_format): return json.dumps(self.records)
            """);
        File.WriteAllText(Path.Combine(folder, "pyplantsim", "__init__.py"), """
            import pandas as pd
            class Plantsim:
                def __init__(self, **kwargs):
                    self.callback = None
                    self.visible = kwargs['visible']
                    self.start_mode = 'none'
                    self.rows = []
                    self.tables = {}
                def __enter__(self): return self
                def __exit__(self, *args): pass
                def start(self): pass
                def load_model(self, path): self.model = path
                def set_event_controller(self, path): self.controller = path
                def set_table(self, path, frame):
                    self.write_path = path
                    self.rows = frame.records
                    self.tables[path] = frame.records
                def register_on_simulation_finished(self, callback): self.callback = callback
                def register_on_simulation_error(self, callback): pass
                def execute_sim_talk(self, code):
                    if code == 'CUSTOM_START':
                        self.start_mode = 'custom'
                        if self.callback: self.callback()
                    else: raise ValueError('Unexpected SimTalk')
                def get_value(self, path):
                    if path != 'root.optimizationDone': raise ValueError('Unexpected completion value path')
                    return self.start_mode != 'none'
                def run_simulation(self):
                    self.start_mode = 'standard'
                    if self.callback: self.callback()
                def get_table(self, path):
                    return pd.DataFrame([{'start': self.start_mode,
                                          'visible': self.visible,
                                          'rows': len(self.rows), 'path': path,
                                          'table_count': len(self.tables),
                                          'orders_rows': len(self.tables.get('.Models.Model.Orders', [])),
                                          'inventory_rows': len(self.tables.get('.Models.Model.Inventory', []))}])
            """);
        var priorPythonPath = Environment.GetEnvironmentVariable("PYTHONPATH");
        Environment.SetEnvironmentVariable("PYTHONPATH", folder + Path.PathSeparator + priorPythonPath);
        try
        {
            var settings = new RunPltSimSettings
            {
                SimulationModelPath = model, SendInputData = true,
                PltsimDataTableWrite = ".Models.Model.Input", PltsimDataTableReturn = ".Models.Model.Output"
            };
            var connector = new RunPlantSim(new ConnectorInstance { Name = "Plant test", ConnectorType = "runpltsim", Settings = settings });
            var input = WorkflowData.From("source", JsonNode.Parse("{\"table\":[{\"id\":1},{\"id\":2}]}")!.AsObject());
            var step = new FlowStep { Action = "fetch_to_json" };
            var standard = (await connector.ExecuteAsync(step, "plant", input, CancellationToken.None)).Data.RequireSingle()["table"]![0]!;
            Check(standard["start"]!.GetValue<string>() == "standard" && standard["rows"]!.GetValue<int>() == 2 &&
                standard["path"]!.GetValue<string>() == settings.PltsimDataTableReturn &&
                !standard["visible"]!.GetValue<bool>(),
                "Plant Simulation runs hidden by default, writes input, and returns the output table");
            settings.PltsimShowSimulation = true;
            var visible = (await connector.ExecuteAsync(step, "plant", input, CancellationToken.None)).Data.RequireSingle()["table"]![0]!;
            Check(visible["visible"]!.GetValue<bool>(), "Plant Simulation show setting reaches the Python runtime");
            settings.PltsimShowSimulation = false;

            settings.PltsimInputTables = new(StringComparer.OrdinalIgnoreCase)
            {
                ["orders"] = ".Models.Model.Orders",
                ["inventory"] = ".Models.Model.Inventory",
                ["upstream-not-connected"] = ".Models.Model.Orders"
            };
            var multipleInputs = new WorkflowData(new[]
            {
                KeyValuePair.Create("orders", JsonNode.Parse("{\"table\":[{\"id\":1},{\"id\":2}]}")!.AsObject()),
                KeyValuePair.Create("inventory", JsonNode.Parse("{\"table\":[{\"sku\":\"A\"}]}")!.AsObject())
            });
            var separated = (await connector.ExecuteAsync(step, "plant", multipleInputs, CancellationToken.None)).Data.RequireSingle()["table"]![0]!;
            Check(separated["table_count"]!.GetValue<int>() == 2 && separated["orders_rows"]!.GetValue<int>() == 2 &&
                separated["inventory_rows"]!.GetValue<int>() == 1,
                "Plant Simulation writes active incoming nodes and ignores stale duplicate table settings");
            settings.PltsimInputTables["inventory"] = "";
            var skippedEmptyTable = (await connector.ExecuteAsync(step, "plant", multipleInputs, CancellationToken.None)).Data.RequireSingle()["table"]![0]!;
            Check(skippedEmptyTable["table_count"]!.GetValue<int>() == 1 && skippedEmptyTable["orders_rows"]!.GetValue<int>() == 2 &&
                skippedEmptyTable["inventory_rows"]!.GetValue<int>() == 0,
                "Plant Simulation skips incoming nodes with an empty DataTable without failing");
            settings.PltsimInputTables["inventory"] = ".Models.Model.Inventory";

            settings.CustomSimStartMode = true; settings.CustomSimStartSimtalk = "CUSTOM_START";
            settings.CustomSimEndMode = true; settings.CustomSimEndValuePath = "root.optimizationDone";
            settings.SendInputData = false;
            var custom = (await connector.ExecuteAsync(step, "plant", new WorkflowData(), CancellationToken.None)).Data.RequireSingle()["table"]![0]!;
            Check(custom["start"]!.GetValue<string>() == "custom" && custom["rows"]!.GetValue<int>() == 0,
                "Plant Simulation runs custom start and waits for the completion value without input");
            settings.CustomSimStartMode = false;
            var standardStartCustomEnd = (await connector.ExecuteAsync(step, "plant", new WorkflowData(), CancellationToken.None)).Data.RequireSingle()["table"]![0]!;
            Check(standardStartCustomEnd["start"]!.GetValue<string>() == "standard",
                "Standard start can wait for the custom completion value");
            settings.CustomSimStartMode = true;
            settings.CustomSimEndMode = false;
            var customStart = (await connector.ExecuteAsync(step, "plant", new WorkflowData(), CancellationToken.None)).Data.RequireSingle()["table"]![0]!;
            Check(customStart["start"]!.GetValue<string>() == "custom", "Custom start waits for the finished callback when custom end is off");
            settings.SendInputData = true; settings.PltsimDataTableWrite = "";
            var noInputTable = (await connector.ExecuteAsync(step, "plant", input, CancellationToken.None)).Data.RequireSingle()["table"]![0]!;
            Check(noInputTable["rows"]!.GetValue<int>() == 0,
                "Plant Simulation allows input writing to be skipped when its DataTable path is empty");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PYTHONPATH", priorPythonPath);
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Console.WriteLine("PASS: " + message);
    }
}
