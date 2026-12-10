using System.Net;
using System.Data.Odbc;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using SimBridge;
using SimBridge.Api;
using SimBridge.Application;
using Microsoft.Extensions.Hosting;

var repo = Directory.GetCurrentDirectory();
while (!File.Exists(Path.Combine(repo, "src", "SimBridge.Engine", "SimBridge.Engine.csproj"))) repo = Directory.GetParent(repo)!.FullName;
var scratch = Path.Combine(Path.GetTempPath(), "simbridge-integration-tests-" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("SIMBRIDGE_WORKSPACE", scratch);
Environment.SetEnvironmentVariable("SIMBRIDGE_APP_DATA", scratch);
var freshWorkspace = new WorkflowRepository().Get();
Check(freshWorkspace.Components.Count == 0 && freshWorkspace.Graph.Nodes.Count == 0 &&
    new WorkflowRepository().ProjectPath is null && new WorkflowRepository().IsJsonWorkflow == false &&
    Directory.EnumerateFiles(AppPaths.BaseDirectory, "connector_*.json").Any() == false,
    "A new workspace starts with an empty unsaved project");
ProjectRepositoryChecks.Run(scratch);
await CreatePdfChecks.Run();
await DataFiddlerChecks.Run();
await ApiChecks.Run();
using (var pythonSetup = Process.Start(new ProcessStartInfo("python", $"-m venv \"{Path.Combine(scratch, ".venv")}\"") { UseShellExecute = false })
    ?? throw new InvalidOperationException("Python is required for integration checks."))
{
    await pythonSetup.WaitForExitAsync();
    if (pythonSetup.ExitCode != 0) throw new InvalidOperationException("Could not create the isolated Python test environment.");
}
await RunPollingChecks.Run();
await StartTriggerChecks.Run();
await GateChecks.Run();
await MemoryFlowChecks.Run();
await PythonChecks.Run();
await PlantSimChecks.Run();
await ConnectorPipelineChecks.Run();
AdxChecks.Run();
var sqlFile = Path.Combine(scratch, "query-test.db");
using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={sqlFile}"))
{
    db.Open();
    using var cmd = db.CreateCommand();
    cmd.CommandText = "CREATE TABLE Orders (Id INTEGER, Name TEXT); INSERT INTO Orders VALUES (1, 'First'), (2, NULL);";
    cmd.ExecuteNonQuery();
}
var sqlSettings = new SqlSettings { Profiles = new() { new SqlProfile { Id = "local", FilePath = sqlFile } }, ProfileId = "local", Query = "SELECT Id, Name FROM Orders ORDER BY Id" };
var sqlInstance = new ConnectorInstance { Id = "sql", Name = "SQL test", ConnectorType = "sql", Settings = sqlSettings };
var sqlConnector = ConnectorRegistry.Build(sqlInstance);
var sqlOutput = Path.Combine(scratch, "sql-test.json");
var sqlPayload = await sqlConnector.FetchToJsonAsync(sqlOutput, CancellationToken.None);
Check(sqlPayload["table"]!.AsArray().Count == 2 && sqlPayload["table"]![1]!.AsObject().ContainsKey("Name") &&
    sqlPayload["table"]![1]!["Name"] is null, "SQL queries SQLite into a table and preserves database nulls");
var originalSqlOutput = File.ReadAllText(sqlOutput);
sqlSettings.MaximumRows = 1;
try { await sqlConnector.FetchToJsonAsync(sqlOutput, CancellationToken.None); throw new Exception("SQL row limit was ignored"); }
catch (InvalidOperationException) { Check(File.ReadAllText(sqlOutput) == originalSqlOutput, "SQL row limit preserves prior output"); }
sqlSettings.MaximumRows = 100;
sqlSettings.Query = "DELETE FROM Orders";
try { await sqlConnector.FetchToJsonAsync(sqlOutput, CancellationToken.None); throw new Exception("SQLite allowed a write"); }
catch (Microsoft.Data.Sqlite.SqliteException) { Check(File.ReadAllText(sqlOutput) == originalSqlOutput, "SQLite connection rejects writes and preserves output"); }
sqlSettings.Query = "SELECT Id AS x, Name AS x FROM Orders";
try { await sqlConnector.FetchToJsonAsync(sqlOutput, CancellationToken.None); throw new Exception("SQL accepted duplicate columns"); }
catch (InvalidOperationException) { Console.WriteLine("PASS: SQL requires unique column aliases"); }
var sqlDefinition = ConnectorRegistry.GetDefinition("sql");
var restoredSql = (SqlSettings)sqlDefinition.ReadSettings(sqlDefinition.WriteSettings(sqlSettings));
Check(restoredSql.Profiles.Single().FilePath == sqlFile && restoredSql.ProfileId == "local", "SQL profiles round-trip through configuration");
sqlSettings.Profiles = new() { new SqlProfile { Id = "local", Provider = "sqlserver", Host = "localhost", Port = 1433, Database = "Example", IntegratedSecurity = true } };
using (var connection = ((SqlConnector)sqlConnector).CreateConnection())
{
    var options = new OdbcConnectionStringBuilder(connection.ConnectionString);
    Check(connection is OdbcConnection odbc && odbc.ConnectionTimeout == sqlSettings.TimeoutSeconds &&
        options.Driver.Trim('{', '}') == "ODBC Driver 18 for SQL Server" && (string)options["Server"] == "{tcp:localhost,1433}" &&
        (string)options["Trusted_Connection"] == "yes" && (string)options["Encrypt"] == "yes" &&
        (string)options["TrustServerCertificate"] == "no" && !options.ContainsKey("PWD"),
        "SQL Server profile uses the external ODBC driver with Windows authentication and verified TLS");
}
sqlSettings.Profiles[0].IntegratedSecurity = false;
sqlSettings.Profiles[0].Username = "reader";
sqlSettings.Profiles[0].Password = "{secret;Encrypt=no}";
using (var connection = ((SqlConnector)sqlConnector).CreateConnection())
{
    var options = new OdbcConnectionStringBuilder(connection.ConnectionString);
    Check((string)options["UID"] == "{reader}" && (string)options["PWD"] == "{{secret;Encrypt=no}}}" &&
        (string)options["Encrypt"] == "yes" && !options.ContainsKey("Trusted_Connection"),
        "SQL Server passes SQL credentials without changing connection options");
}
sqlSettings.Profiles[0] = new SqlProfile { Id = "local", Provider = "postgresql", Database = "Example", Username = "reader" };
using (var connection = ((SqlConnector)sqlConnector).CreateConnection())
    Check(connection is Npgsql.NpgsqlConnection && new Npgsql.NpgsqlConnectionStringBuilder(connection.ConnectionString).SslMode == Npgsql.SslMode.VerifyFull, "PostgreSQL profile enables certificate-verified TLS");
var debugInstance = new ConnectorInstance { Id = "debug-test", Name = "Checkpoint", ConnectorType = "debug", Settings = new DebugSettings { Message = "Test checkpoint", PauseSeconds = 30 } };
Check(ConnectorRegistry.GetDefinition("debug").Actions.Count == 3, "Debug is discovered with print, pause and breakpoint actions");
var debugRuntime = new ConnectorRuntime();
var debugLogs = new List<string>();
debugRuntime.MessageLogged += debugLogs.Add;
var debugExecutor = new FlowExecutor(debugRuntime);
var debugFlow = new ConnectorFlow { ExecutionNodes = [new() { NodeId = "debug", Steps = new() {
    new() { ConnectorId = debugInstance.Id, Action = "debug_print" },
    new() { ConnectorId = debugInstance.Id, Action = "debug_pause" },
    new() { ConnectorId = debugInstance.Id, Action = "debug_print" }
} }] };
using (var debugCancel = new CancellationTokenSource())
{
    debugExecutor.StepProgress += result => { if (result.Step.Action == "debug_pause" && result.Status == "running") debugCancel.CancelAfter(50); };
    var debugResults = await debugExecutor.ExecuteAsync(debugFlow, new ConnectorConfigFile { Connectors = new() { debugInstance } }, debugCancel.Token).WaitAsync(TimeSpan.FromSeconds(5));
    Check(debugResults.Count == 2 && debugResults[0].Message.Contains("Test checkpoint") && debugResults[1].Status == "cancelled", "Debug prints and cancellation interrupts its pause before downstream actions");
    Check(debugLogs.Any(log => log.Contains("Test checkpoint")), "Debug messages reach application logs");
}
((DebugSettings)debugInstance.Settings).PauseSeconds = 1;
var debugWatch = System.Diagnostics.Stopwatch.StartNew();
var breakpointRuntime = new ConnectorRuntime();
var breakpointFlow = new ConnectorFlow { ExecutionNodes = [new() { NodeId = "breakpoint", Steps = new() {
    new() { ConnectorId = debugInstance.Id, Action = "debug_breakpoint" },
    new() { ConnectorId = debugInstance.Id, Action = "debug_print" }
} }] };
var breakpointConfig = new ConnectorConfigFile { Connectors = new() { debugInstance } };
var waitingRun = new FlowExecutor(breakpointRuntime).ExecuteAsync(breakpointFlow, breakpointConfig);
Check(!waitingRun.IsCompleted && breakpointRuntime.Breakpoints.Length == 1, "Manual breakpoint holds execution");
breakpointRuntime.Resume(breakpointRuntime.Breakpoints.Single().Id);
var resumedResults = await waitingRun.WaitAsync(TimeSpan.FromSeconds(5));
Check(resumedResults.Count == 2 && resumedResults.All(result => result.Status == "completed") && breakpointRuntime.Breakpoints.Length == 0, "Resume releases the breakpoint and executes downstream actions");
using (var breakpointCancel = new CancellationTokenSource())
{
    var cancelledRun = new FlowExecutor(breakpointRuntime).ExecuteAsync(breakpointFlow, breakpointConfig, breakpointCancel.Token);
    breakpointCancel.Cancel();
    var cancelledResults = await cancelledRun.WaitAsync(TimeSpan.FromSeconds(5));
    Check(cancelledResults.Count == 1 && cancelledResults[0].Status == "cancelled" && breakpointRuntime.Breakpoints.Length == 0, "Cancellation clears breakpoint without running downstream actions");
}
await ConnectorRegistry.Build(debugInstance).ExecuteActionAsync(new FlowStep { Action = "debug_pause" }, CancellationToken.None);
Check(debugWatch.Elapsed >= TimeSpan.FromMilliseconds(900), "Debug timed pause waits before completing");
Check(ConnectorRegistry.ListDefinitions().Any(definition => definition.Type == "json_fiddler"), "Connector definitions are discovered automatically");
Check(ConnectorRegistry.GetDefinition("json_fiddler").DisplayName == "Data Fiddler", "Data Fiddler keeps its existing stored type ID");
Check(ConnectorRegistry.GetDefinition("debug").Category == ComponentCategory.System &&
    ConnectorRegistry.GetDefinition("json_fiddler").Category == ComponentCategory.Tool &&
    ConnectorRegistry.GetDefinition("excel").Category == ComponentCategory.Connector &&
    ConnectorRegistry.GetDefinition("typescript").Category == ComponentCategory.Advanced &&
    ConnectorRegistry.ListDefinitions().Select(definition => definition.Type).Distinct(StringComparer.OrdinalIgnoreCase).Count() == ConnectorRegistry.ListDefinitions().Count,
    "Each component type has one definition and an explicit library category");
var workbook = Path.Combine(scratch, "orders.xlsx");
using (var book = new XLWorkbook()) { var sheet = book.AddWorksheet("Orders"); sheet.Cell(1, 1).Value = "Order"; sheet.Cell(2, 1).Value = "A123"; book.SaveAs(workbook); }
File.WriteAllText(Path.Combine(scratch, "fiddler-a.json"), """
{"table":[
  {"ProductCode":"P1","Quantity":"7","Status":"ready","Secret":"a","Name":"First"},
  {"ProductCode":"P2","Quantity":"2","Status":"ready","Secret":"b","Name":"Second"},
  {"ProductCode":"P3","Quantity":"9","Status":"obsolete","Secret":"c","Name":"Third"}
]}
""");
File.WriteAllText(Path.Combine(scratch, "fiddler-b.json"), """
{"table":[
  {"ProductCode":"P1","Quantity":"8","Status":"ready","Secret":"d","Name":"Fourth"},
  {"ProductCode":"P4","Quantity":"5","Status":"ready","Secret":"e","Name":"Fifth"}
]}
""");
var fiddlerInstance = new ConnectorInstance
{
    Id = "fiddler", Name = "Prepare records", ConnectorType = "json_fiddler",
    Settings = new JsonFiddlerSettings
    {
        Operations = new()
        {
            new() { Type = "delete_records", Field = "Status", Operator = "equals", Value = "obsolete" },
            new() { Type = "filter", Field = "Quantity", Operator = "greater_than", Value = "2" },
            new() { Type = "remove_columns", Fields = new() { "Secret", "Name" } },
            new() { Type = "rename_field", Field = "ProductCode", TargetField = "SKU" },
            new() { Type = "set_value", Field = "Active", ValueType = "boolean", Value = "true" },
            new() { Type = "sort", Field = "Quantity", Descending = true },
            new() { Type = "distinct", Field = "SKU" },
            new() { Type = "limit", Count = 2 }
        }
    }
};
var fiddlerInputA = JsonStore.ReadJsonFile(Path.Combine(scratch, "fiddler-a.json")).AsObject();
var fiddlerInputB = JsonStore.ReadJsonFile(Path.Combine(scratch, "fiddler-b.json")).AsObject();
var fiddlerInputs = new WorkflowData(new Dictionary<string, JsonObject> { ["first"] = fiddlerInputA, ["second"] = fiddlerInputB });
async Task<JsonObject> RunFiddler(ConnectorInstance instance, WorkflowData input) =>
    (await new JsonFiddlerConnector(instance).ExecuteAsync(new FlowStep { Action = "fetch_to_json" }, "fiddler", input, CancellationToken.None)).Data.RequireSingle();
var fiddled = await RunFiddler(fiddlerInstance, fiddlerInputs);
var fiddledRecords = fiddled["table"]!.AsArray();
Check(fiddledRecords.Count == 2 && fiddledRecords[0]!["SKU"]!.GetValue<string>() == "P1" && fiddledRecords[1]!["SKU"]!.GetValue<string>() == "P4", "JSON Fiddler merges, filters, sorts, deduplicates and limits records");
Check(fiddledRecords.All(record => record!["Secret"] is null && record["Name"] is null && record["Active"]!.GetValue<bool>()), "JSON Fiddler removes selected columns from every row, renames columns and assigns typed values");
Check(fiddled["table"] is JsonArray, "JSON Fiddler output preserves the records envelope");
var rangeInstance = new ConnectorInstance
{
    Id = "fiddler-ranges", Name = "Remove ranges", ConnectorType = "json_fiddler",
    Settings = new JsonFiddlerSettings
    {
        Operations = new()
        {
            new() { Type = "remove_rows_range", RangeStart = 1, RangeEnd = 6 },
            new() { Type = "remove_columns_range", RangeStart = 2, RangeEnd = 2 }
        }
    }
};
var rangeOutput = (await RunFiddler(rangeInstance, WorkflowData.From("first", fiddlerInputA)))["table"]!.AsArray();
Check(rangeOutput.Count == 0, "JSON Fiddler removes one-based row ranges including rows 1 through 6");
rangeInstance.Settings = new JsonFiddlerSettings
{
    Operations = new() { new() { Type = "remove_columns_range", RangeStart = 2, RangeEnd = 2 } }
};
rangeOutput = (await RunFiddler(rangeInstance, WorkflowData.From("first", fiddlerInputA)))["table"]!.AsArray();
Check(rangeOutput.All(row => row!.AsObject().Count == 4 && !row.AsObject().ContainsKey("Quantity")), "JSON Fiddler removes the one-based second column from each row");
try
{
    await RunFiddler(fiddlerInstance, new WorkflowData(new Dictionary<string, JsonObject> { ["invalid"] = new JsonObject() }));
    throw new Exception("FAILED: Data Fiddler accepted an invalid envelope");
}
catch (InvalidOperationException) { Console.WriteLine("PASS: Data Fiddler rejects an invalid incoming envelope"); }
try { JsonFiddlerConnector.ResolveDataFile(Path.GetFullPath("../outside.json", scratch)); throw new Exception("FAILED: JSON Fiddler accepted an outside path"); }
catch (InvalidOperationException) { Console.WriteLine("PASS: JSON Fiddler confines files to the project folder"); }
Check(JsonFiddlerConnector.ResolveDataFile("inputs/orders.json") == Path.Combine(scratch, "inputs", "orders.json"),
    "Project data paths can address subfolders without an implicit data directory");
Check(!ConnectorRegistry.ListConnectors().Contains("http_file_service"), "HTTP File Service is no longer available");
var branchSource = new ConnectorInstance { Id = "branch-source", Name = "Branch source", ConnectorType = "excel", Settings = new ExcelSettings { FilePath = workbook, SheetName = "Orders" } };
var branchA = new ConnectorInstance { Id = "branch-a", Name = "Branch A", ConnectorType = "json_fiddler", Settings = new JsonFiddlerSettings { Operations = new() { new() { Type = "set_value", Field = "Branch", Value = "A" } } } };
var branchB = new ConnectorInstance { Id = "branch-b", Name = "Branch B", ConnectorType = "json_fiddler", Settings = new JsonFiddlerSettings { Operations = new() { new() { Type = "set_value", Field = "Branch", Value = "B" } } } };
var branchMerge = new ConnectorInstance { Id = "branch-merge", Name = "Merge", ConnectorType = "json_fiddler", Settings = new JsonFiddlerSettings() };
var branchConfig = new ConnectorConfigFile { Connectors = new() { branchSource, branchA, branchB, branchMerge,
    new() { Id = "save-a", ConnectorType = "save_json", Settings = new SaveJsonSettings() },
    new() { Id = "save-b", ConnectorType = "save_json", Settings = new SaveJsonSettings() },
    new() { Id = "save-merge", ConnectorType = "save_json", Settings = new SaveJsonSettings() } } };
WorkflowNode BranchNode(string id, string connectorId, string output) => new() { Id = id, ConnectorId = connectorId, Actions = new() { new() { Action = "fetch_to_json", Enabled = true, OutputPath = output } } };
WorkflowNode SaveNode(string id, string output) => new() { Id = id, ConnectorId = id, Actions = new() { new() { Action = "save_json", Enabled = true, OutputPath = output } } };
var branchGraph = new WorkflowGraph
{
    Nodes = new()
    {
        BranchNode("source", branchSource.Id, "branch-source.json"),
        BranchNode("a", branchA.Id, "branch-a.json"),
        BranchNode("b", branchB.Id, "branch-b.json"),
        BranchNode("merge", branchMerge.Id, ""),
        SaveNode("save-a", "branch-a.json"), SaveNode("save-b", "branch-b.json"),
        SaveNode("save-merge", "branch-merged.json")
    },
    Connections = new()
    {
        new() { SourceNodeId = "source", TargetNodeId = "a" },
        new() { SourceNodeId = "source", TargetNodeId = "b" },
        new() { SourceNodeId = "a", TargetNodeId = "merge" },
        new() { SourceNodeId = "b", TargetNodeId = "merge" },
        new() { SourceNodeId = "a", TargetNodeId = "save-a" },
        new() { SourceNodeId = "b", TargetNodeId = "save-b" },
        new() { SourceNodeId = "merge", TargetNodeId = "save-merge" }
    }
};
var branchFlow = new WorkflowGraphService().Compile(branchGraph, branchConfig, "Parallel branches");
Check(branchFlow.ExecutionNodes.Single(node => node.NodeId == "merge").Dependencies.Count == 2, "Workflow compiler preserves branch and merge dependencies");
var disabledConnector = new ConnectorInstance { Id = "disabled-connector", Name = "Disabled connector", ConnectorType = "json_fiddler", Enabled = false, Settings = new JsonFiddlerSettings() };
var disabledGraph = new WorkflowGraph
{
    Nodes = new() { BranchNode("enabled", branchSource.Id, "branch-source.json"), BranchNode("disabled", disabledConnector.Id, "") }
};
var disabledFlow = new WorkflowGraphService().Compile(disabledGraph,
    new ConnectorConfigFile { Connectors = new() { branchSource, disabledConnector } }, "Disabled component check");
Check(disabledFlow.ExecutionNodes.Count == 1 && disabledFlow.ExecutionNodes[0].NodeId == "enabled",
    "Disabled components are excluded from workflow root and connectivity checks");
var disabledRunDocument = new WorkflowDocument
{
    Components = new()
    {
        new ComponentInstance { Id = "run-enabled", Name = "Run source", Type = "excel", Enabled = true,
            Settings = ConnectorRegistry.GetDefinition("excel").WriteSettings(new ExcelSettings { FilePath = workbook, SheetName = "Orders" }),
            Pipeline = OrdersPipeline() },
        new ComponentInstance { Id = "run-disabled", Name = "Disabled ADX", Type = "adx", Enabled = false,
            Settings = ConnectorRegistry.GetDefinition("adx").WriteSettings(new AdxSettings()) }
    },
    Graph = new WorkflowGraph
    {
        Nodes = new() { BranchNode("run-enabled-node", "run-enabled", "disabled-check.json"), BranchNode("run-disabled-node", "run-disabled", "") }
    }
};
await using (var disabledRunCoordinator = new RunCoordinator())
{
    var disabledRun = disabledRunCoordinator.Start(disabledRunDocument, "run-enabled-node");
    for (var i = 0; i < 100 && disabledRun.Status == "running"; i++)
    {
        await Task.Delay(50);
        disabledRun = disabledRunCoordinator.Get()!;
    }
    Check(disabledRun.Status == "completed" && disabledRun.PlannedNodeIds.SequenceEqual(new[] { "run-enabled-node" }),
        "Disabled components skip required-field checks and are absent from the run plan");
}
var branchEvents = new List<FlowStepResult>();
var branchEventGate = new object();
var branchExecutor = new FlowExecutor(new ConnectorRuntime());
branchExecutor.StepProgress += result => { lock (branchEventGate) branchEvents.Add(result); };
var branchResults = await branchExecutor.ExecuteAsync(branchFlow, branchConfig);
var mergedRecords = JsonStore.ReadJsonFile(Path.Combine(scratch, "branch-merged.json"))["table"]!.AsArray();
Check(branchResults.Count == 7 && branchResults.All(result => result.Status == "completed") && mergedRecords.Count == 2, "Parallel branches execute before their merge node");
var firstBranchCompletion = branchEvents.FindIndex(result => result.Status == "completed" && result.Step.ConnectorId is "branch-a" or "branch-b");
Check(branchEvents.Take(firstBranchCompletion).Count(result => result.Status == "running" && result.Step.ConnectorId is "branch-a" or "branch-b") == 2, "Sibling branch actions overlap before either completes");
branchGraph.Nodes.Single(node => node.Id == "save-b").Actions[0].OutputPath = "branch-a.json";
try
{
    var conflictingFlow = new WorkflowGraphService().Compile(branchGraph, branchConfig, "Conflicting branches");
    await new FlowExecutor(new ConnectorRuntime()).ExecuteAsync(conflictingFlow, branchConfig);
    throw new Exception("FAILED: Parallel branches wrote to the same output file");
}
catch (InvalidOperationException ex) when (ex.Message.Contains("same output file"))
{ Console.WriteLine("PASS: Parallel output conflicts are rejected before execution"); }
branchGraph.Nodes.Single(node => node.Id == "save-b").Actions[0].OutputPath = "branch-b.json";
File.Delete(Path.Combine(scratch, "branch-a.json"));
File.Delete(Path.Combine(scratch, "branch-b.json"));
var conditionalGraph = new WorkflowGraph
{
    Nodes = branchGraph.Nodes.Where(node => node.Id is "source" or "a" or "b" or "save-a" or "save-b").ToList(),
    Connections = new()
    {
        new() { SourceNodeId = "source", TargetNodeId = "a", Condition = "field_equals", Field = "Order", Value = "A123" },
        new() { SourceNodeId = "source", TargetNodeId = "b", Condition = "field_equals", Field = "Order", Value = "missing" },
        new() { SourceNodeId = "a", TargetNodeId = "save-a" },
        new() { SourceNodeId = "b", TargetNodeId = "save-b" }
    }
};
var conditionalConfig = new ConnectorConfigFile { Connectors = branchConfig.Connectors.Where(c => c.Id is "branch-source" or "branch-a" or "branch-b" or "save-a" or "save-b").ToList() };
var conditionalFlow = new WorkflowGraphService().Compile(conditionalGraph, conditionalConfig, "Conditional branches");
var conditionalResults = await new FlowExecutor(new ConnectorRuntime()).ExecuteAsync(conditionalFlow, conditionalConfig);
Check(File.Exists(Path.Combine(scratch, "branch-a.json")) && !File.Exists(Path.Combine(scratch, "branch-b.json")) &&
    conditionalResults.Any(result => result.Step.ConnectorId == "branch-b" && result.Status == "skipped"), "Connection conditions execute only matching branches");
var config = new ConnectorConfigFile { Connectors = new() { new ConnectorInstance { Id = "excel-1", Name = "Orders", ConnectorType = "excel", Settings = new ExcelSettings { FilePath = workbook, SheetName = "Orders" } } } };
var graph = new WorkflowGraph { Nodes = new() { new WorkflowNode { Id = "node-1", ConnectorId = "excel-1", X = 50, Y = 100, Actions = new() { new WorkflowNodeAction { Action = "fetch_to_json", Enabled = true } } } } };
var outputInput = Path.Combine(AppPaths.BaseDirectory, "output-mode-source.json");
JsonStore.WriteJsonFile(outputInput, new JsonObject { ["table"] = new JsonArray(new JsonObject { ["Value"] = "A" }) });
var outputConfig = new ConnectorConfigFile { Connectors = new() { new ConnectorInstance {
    Id = "output-test", Name = "Output mode test", ConnectorType = "read_data",
    Settings = new ReadDataSettings { InputPath = "output-mode-source.json" }
} } };
outputConfig.Connectors.Add(new ConnectorInstance { Id = "save-output", ConnectorType = "save_json", Settings = new SaveJsonSettings() });
var outputStep = new FlowStep { ConnectorId = "save-output", ConnectorType = "save_json", Action = "save_json", OutputPath = "output-mode-target.json", OutputMode = "create" };
var outputFlow = new ConnectorFlow
{
    ExecutionNodes = [
        new() { NodeId = "read-output", Steps = [new() { ConnectorId = "output-test", Action = "read_data", DataBehavior = FlowDataBehavior.Source }] },
        new() { NodeId = "save-output", Dependencies = [new() { SourceNodeId = "read-output" }], Steps = [outputStep] }
    ]
};
var outputExecutor = new FlowExecutor(new ConnectorRuntime());
Check((await outputExecutor.ExecuteAsync(outputFlow, outputConfig)).Last().Status == "completed", "Create-new JSON output writes inside the project folder");
Check((await outputExecutor.ExecuteAsync(outputFlow, outputConfig)).Last().Status == "failed", "Create-new JSON output refuses to replace an existing file");
outputStep.OutputMode = "overwrite";
Check((await outputExecutor.ExecuteAsync(outputFlow, outputConfig)).Last().Status == "completed", "Overwrite mode accepts an existing records file");
outputStep.OutputPath = "../outside.json";
try
{
    await outputExecutor.ExecuteAsync(outputFlow, outputConfig);
    throw new Exception("JSON output escaped the project folder");
}
catch (InvalidOperationException ex) when (ex.Message.Contains("inside the project folder"))
{
    Check(!File.Exists(Path.GetFullPath("../outside.json", scratch)), "JSON output cannot escape the project folder");
}
var startDefinition = ConnectorRegistry.GetDefinition("start");
graph.Nodes[0].X = 360;
var apiFixture = new WorkflowDocument
{
    Name = "Production planning",
    Components = new()
    {
        new() { Id = "start-1", Name = "Start", Type = "start", Settings = startDefinition.WriteSettings(new StartSettings { Recurring = !args.Contains("--serve") }) },
        new() { Id = "excel-1", Name = "Orders", Type = "excel", Settings = ConnectorRegistry.GetDefinition("excel").WriteSettings(config.Connectors[0].Settings),
            Pipeline = OrdersPipeline() },
        new() { Id = "save-1", Name = "Save orders", Type = "save_json", Settings = ConnectorRegistry.GetDefinition("save_json").WriteSettings(new SaveJsonSettings()) }
    },
    Graph = new WorkflowGraph
    {
        Nodes = new()
        {
            new() { Id = "start-node", ConnectorId = "start-1", X = 40, Actions = new() { new() { Action = "start_flow", Enabled = true } } },
            graph.Nodes[0],
            new() { Id = "save-node", ConnectorId = "save-1", X = 680, Actions = new() { new() { Action = "save_json", Enabled = true, OutputPath = "orders.json" } } }
        },
        Connections = new() { new() { SourceNodeId = "start-node", TargetNodeId = "node-1" }, new() { SourceNodeId = "node-1", TargetNodeId = "save-node" } }
    }
};
var fixtureRepository = new WorkflowRepository();
if (!args.Contains("--serve")) await StartTriggerChecks.RunAfterFailure(apiFixture, workbook, scratch);
if (args.Contains("--serve"))
    fixtureRepository.SaveProject(apiFixture, Path.Combine(scratch, "fixture.inco"), separateCopy: true);
var fixturePath = Path.Combine(scratch, args.Contains("--serve") ? "fixture.inco" : "import-fixture.json");
if (!args.Contains("--serve")) File.WriteAllText(fixturePath, JsonSerializer.Serialize(apiFixture, AppPaths.JsonOptions));
fixtureRepository.Open(fixturePath);
var host = await LocalApi.StartAsync(Path.Combine(repo, "frontend", "dist"), args.Contains("--serve") ? 5178 : 0,
    "integration-test-session", fixtureRepository);
if (args.Contains("--serve"))
{
    Console.WriteLine("Test workspace: " + scratch);
    Console.WriteLine(host.LaunchUrl);
    await host.App.WaitForShutdownAsync();
    return;
}
try
{
    using var client = new HttpClient { BaseAddress = new Uri(host.LaunchUrl.Split('#')[0]) };
    Check((await client.GetAsync("api/workflow")).StatusCode == HttpStatusCode.Unauthorized, "API rejects unauthenticated requests");
    client.DefaultRequestHeaders.Add("X-SimBridge-Session", "integration-test-session");
    client.DefaultRequestHeaders.Add("Origin", "https://untrusted.example");
    Check((await client.GetAsync("api/workflow")).StatusCode == HttpStatusCode.Unauthorized, "API rejects foreign browser origins");
    client.DefaultRequestHeaders.Remove("Origin");
    var document = (await client.GetFromJsonAsync<WorkflowDocument>("api/workflow"))!;
    Check(document.Components.Any(c => c.Id == "excel-1") && document.Graph.Nodes.Any(n => n.Id == "node-1") && document.Components.Count(c => c.Type == "start") == 1, "Canonical workflow loads with stable IDs");
    (await client.PutAsJsonAsync("api/project/trust", new { trusted = true })).EnsureSuccessStatusCode();
    var blockedJsonRun = await client.PostAsJsonAsync("api/runs", new { revision = document.Revision });
    Check(blockedJsonRun.StatusCode == HttpStatusCode.Forbidden &&
          (await blockedJsonRun.Content.ReadAsStringAsync()).Contains(".inco project"),
        "Trusted JSON workflows must be saved as .inco before running");
    await Task.Delay(1200);
    var jsonDeadlines = await client.GetFromJsonAsync<Dictionary<string, DateTimeOffset>>("api/start-schedule");
    Check(jsonDeadlines is { Count: 0 }, "Recurring starts are disarmed for JSON workflows");
    var excelSample = document.Components.Single(component => component.Id == "excel-1");
    (await client.PostAsJsonAsync("api/connector-settings/excel-1/sample",
        new { component = excelSample, fileName = "offline.json", fileJson = """{"table":[{"Order":"Offline"}]}""" })).EnsureSuccessStatusCode();
    var samplePreview = await (await client.PostAsJsonAsync("api/connector-settings/excel-1/preview",
        new { component = excelSample, through = 4, describe = true })).Content.ReadFromJsonAsync<ConnectorPipelinePreview>();
    Check(samplePreview?.Valid == true && samplePreview.Semantics?.Rows[0]?["Order"]?.GetValue<string>() == "Offline",
        "Table samples are imported and evaluated offline.");
    var storedSample = new ConnectorSamples().Get("excel-1");
    Check(storedSample?.Source == "offline.json" && storedSample.Rows[0]?["Order"]?.GetValue<string>() == "Offline",
        "A new sample store can reopen the saved data.");
    var invalid = document.Copy(); invalid.Graph.Connections.Add(new() { SourceNodeId = "node-1", TargetNodeId = "missing" });
    var response = await client.PutAsJsonAsync("api/workflow", invalid);
    response.EnsureSuccessStatusCode();
    var saved = (await response.Content.ReadFromJsonAsync<SaveResult>())!;
    Check(saved.Diagnostics.Count > 0 && File.Exists(Path.Combine(scratch, ".simbridge-draft.json")), "Invalid draft remains saved for editing");
    await Task.Delay(1100);
    Check((await client.GetAsync("api/workflow")).IsSuccessStatusCode, "Scheduler keeps the API alive while an invalid draft is saved");
    Check((await client.PutAsJsonAsync("api/workflow", document)).StatusCode == HttpStatusCode.Conflict, "Stale saves rejected");
    document.Revision = saved.Document.Revision;
    saved = (await (await client.PutAsJsonAsync("api/workflow", document)).Content.ReadFromJsonAsync<SaveResult>())!;
    document = saved.Document;
    var rawPath = Path.Combine(scratch, "wrong-extension.json");
    Check((await client.PutAsJsonAsync("api/project", new { path = rawPath, document })).StatusCode == HttpStatusCode.BadRequest &&
          !File.Exists(rawPath), "JSON migration requires the .inco extension");
    saved = (await (await client.PutAsJsonAsync("api/project", new { path = Path.Combine(scratch, "migrated.inco"), document }))
        .Content.ReadFromJsonAsync<SaveResult>())!;
    document = saved.Document;
    var runResponse = await client.PostAsJsonAsync("api/runs", new { revision = document.Revision });
    runResponse.EnsureSuccessStatusCode();
    var run = (await runResponse.Content.ReadFromJsonAsync<RunSnapshot>())!;
    for (var i = 0; i < 100; i++) { await Task.Delay(50); run = (await client.GetFromJsonAsync<RunSnapshot>("api/runs/current"))!; if (run.Status != "running") break; }
    Check(run.Status == "completed" && run.Events.Where(e => e.NodeId == "node-1").Select(e => e.Status).SequenceEqual(new[] { "running", "completed" }), "Real Excel workflow emits ordered progress and completes");
    using var connectorInfo = JsonDocument.Parse(await client.GetStringAsync("api/connector-settings/excel-1"));
    Check(connectorInfo.RootElement.GetProperty("latest").GetProperty("preview").GetProperty("semantics").GetProperty("rows")[0].GetProperty("Order").GetString() == "A123",
        "The connector editor can see the latest run separately from its saved sample.");
    Check(File.ReadAllText(Path.Combine(AppPaths.BaseDirectory, "orders.json")).Contains("A123"), "Excel execution produces records envelope");
    using var preview = JsonDocument.Parse(await client.GetStringAsync("api/data/content?name=orders.json"));
    Check(preview.RootElement.GetProperty("total").GetInt32() == 1, "Data preview returns generated records");
    Check((await client.GetAsync("api/data/content?name=..%2Forders.xlsx")).StatusCode == HttpStatusCode.BadRequest, "Data preview rejects directory traversal");
    var copied = await client.PostAsJsonAsync("api/data/duplicate", new { name = "orders.json", newName = "explorer-copy.json" });
    copied.EnsureSuccessStatusCode();
    Check(File.Exists(Path.Combine(AppPaths.BaseDirectory, "explorer-copy.json")), "Data explorer duplicates records files");
    var renamed = await client.PostAsJsonAsync("api/data/rename", new { name = "explorer-copy.json", newName = "explorer-renamed.json" });
    renamed.EnsureSuccessStatusCode();
    Check(!File.Exists(Path.Combine(AppPaths.BaseDirectory, "explorer-copy.json")) && File.Exists(Path.Combine(AppPaths.BaseDirectory, "explorer-renamed.json")), "Data explorer renames records files");
    using var editablePreview = JsonDocument.Parse(await client.GetStringAsync("api/data/content?name=explorer-renamed.json"));
    var ticks = editablePreview.RootElement.GetProperty("modifiedTicks").GetString();
    var editedRow = (JsonObject)JsonNode.Parse(editablePreview.RootElement.GetProperty("table")[0].GetRawText())!;
    editedRow[editedRow.First().Key] = "EDITED";
    var edited = await client.PutAsJsonAsync("api/data/row", new { name = "explorer-renamed.json", index = 0, modifiedTicks = ticks, row = editedRow });
    edited.EnsureSuccessStatusCode();
    Check(File.ReadAllText(Path.Combine(AppPaths.BaseDirectory, "explorer-renamed.json")).Contains("EDITED"), "Data explorer updates a row while preserving records envelope");
    Check((await client.PutAsJsonAsync("api/data/row", new { name = "explorer-renamed.json", index = 0, modifiedTicks = ticks, row = new { Order = "STALE" } })).StatusCode == HttpStatusCode.BadRequest, "Data explorer rejects stale row edits");
    var legacyName = "legacy-table.json";
    var legacyFile = Path.Combine(AppPaths.BaseDirectory, legacyName);
    File.WriteAllText(legacyFile, """{"records":[{"Order":"Legacy"}]}""");
    using var legacyPreview = JsonDocument.Parse(await client.GetStringAsync($"api/data/content?name={legacyName}"));
    var tableFiles = (await client.GetFromJsonAsync<string[]>("api/data/table-files"))!;
    Check(legacyPreview.RootElement.GetProperty("table").ValueKind == JsonValueKind.Null && !tableFiles.Contains(legacyName),
        "Data explorer shows legacy files as raw JSON and excludes them from table pickers");
    var mixedName = "editable-table.json";
    var mixedFile = Path.Combine(AppPaths.BaseDirectory, mixedName);
    var beforeEdit = """{"table":[{"Order":"A"},{"Order":"B"}]}""";
    File.WriteAllText(mixedFile, beforeEdit);
    using var tablePreview = JsonDocument.Parse(await client.GetStringAsync($"api/data/content?name={mixedName}"));
    var mixedTicks = tablePreview.RootElement.GetProperty("modifiedTicks").GetString();
    var mixedEdit = await client.PutAsJsonAsync("api/data/row", new { name = mixedName, index = 1, modifiedTicks = mixedTicks, row = new { Order = 2 } });
    Check(mixedEdit.StatusCode == HttpStatusCode.BadRequest && File.ReadAllText(mixedFile) == beforeEdit,
        "Data explorer preserves the file when an edit mixes a column's data types");
    Check((await client.PostAsJsonAsync("api/data/rename", new { name = "explorer-renamed.json", newName = "../outside.json" })).StatusCode == HttpStatusCode.BadRequest, "Data explorer refuses paths outside the project folder");
    Check((await client.DeleteAsync("api/data/file?name=import-fixture.json")).StatusCode == HttpStatusCode.BadRequest, "Data explorer protects workspace configuration files");
    Directory.CreateDirectory(Path.Combine(scratch, ".private"));
    File.WriteAllText(Path.Combine(scratch, ".private", "test.json"), """{"table":[{"Order":"Private"}]}""");
    var listedFiles = await client.GetFromJsonAsync<JsonArray>("api/data");
    Check(listedFiles!.Any(file => (string?)file?["name"] == "explorer-renamed.json") &&
          listedFiles.All(file => !((string?)file?["name"] ?? "").StartsWith(".private")),
        "Data explorer lists project-folder data and skips hidden folders");
    Check((await client.GetAsync("api/data/content?name=.private/test.json")).StatusCode == HttpStatusCode.BadRequest,
        "Data explorer rejects direct reads from hidden folders");
    (await client.DeleteAsync("api/data/file?name=explorer-renamed.json")).EnsureSuccessStatusCode();
    Check(!File.Exists(Path.Combine(AppPaths.BaseDirectory, "explorer-renamed.json")), "Data explorer deletes records files");
    document.Components.Single(component => component.Id == "excel-1").Settings["file_path"] = Path.Combine(scratch, "missing.xlsx");
    saved = (await (await client.PutAsJsonAsync("api/workflow", document)).Content.ReadFromJsonAsync<SaveResult>())!;
    document = saved.Document;
    (await client.PostAsJsonAsync("api/runs", new { revision = document.Revision })).EnsureSuccessStatusCode();
    for (var i = 0; i < 100; i++) { await Task.Delay(50); run = (await client.GetFromJsonAsync<RunSnapshot>("api/runs/current"))!; if (run.NodeRetries.Count > 0) break; }
    Check(run.Status == "running" && run.NodeRetries.Single().NodeId == "node-1" &&
        run.Events.Any(e => e.Status == "failed" && e.Message.Contains("missing.xlsx")), "Connector errors reach run inspection and offer retry on the failed node");
    (await client.PostAsync($"api/runs/{run.Id}/cancel", null)).EnsureSuccessStatusCode();
    for (var i = 0; i < 100; i++) { await Task.Delay(50); run = (await client.GetFromJsonAsync<RunSnapshot>("api/runs/current"))!; if (run.Status != "running") break; }
    Check(run.Status == "cancelled" && run.NodeRetries.Count == 0, "Cancelling a failed node releases the paused run");
    var programId = "run-external-program-test";
    var waitNodeId = "run-external-program-wait-test";
    document.Components.Add(new ComponentInstance { Id = programId, Name = "Test external program", Type = "run_external_program",
        Settings = ConnectorRegistry.GetDefinition("run_external_program").WriteSettings(new RunExternalProgramSettings { ProgramPath = workbook, ResponseTimeoutMinutes = 5 }),
        Pipeline = new ConnectorPipelineSettings { SavedThrough = 4, Validation = new() { Schema = "{}" } } });
    document.Graph.Nodes.Add(new WorkflowNode { Id = waitNodeId, ConnectorId = programId,
        Actions = new() { new WorkflowNodeAction { Action = "wait_for_response", Enabled = true } } });
    saved = (await (await client.PutAsJsonAsync("api/workflow", document)).Content.ReadFromJsonAsync<SaveResult>())!;
    var missingResponse = await client.PostAsJsonAsync("api/runs", new { revision = saved.Document.Revision, nodeId = waitNodeId });
    Check(missingResponse.StatusCode == HttpStatusCode.BadRequest &&
          (await missingResponse.Content.ReadAsStringAsync()).Contains("Choose a response file path"),
        "External-program response wait requires a configured response path");
    var launchOnly = StartTriggers.Select(saved.Document, waitNodeId);
    launchOnly.Graph.Nodes.Single().Actions.Single().Action = "start_program";
    var launchFlow = new WorkflowGraphService().Compile(launchOnly.Graph, launchOnly.ToConfig(), launchOnly.Name);
    Check(launchFlow.ExecutionNodes.Single().Steps.Single().Action == "start_program",
        "Launching an external program without waiting allows a blank response path");
    document = saved.Document;
    document.Components.Single(component => component.Id == programId).Settings["response_file_path"] = Path.Combine(scratch, "never.json");
    saved = (await (await client.PutAsJsonAsync("api/workflow", document)).Content.ReadFromJsonAsync<SaveResult>())!;
    var waitRunResponse = await client.PostAsJsonAsync("api/runs", new { revision = saved.Document.Revision, nodeId = waitNodeId });
    if (!waitRunResponse.IsSuccessStatusCode) throw new Exception("Could not start response wait: " + await waitRunResponse.Content.ReadAsStringAsync());
    run = (await waitRunResponse.Content.ReadFromJsonAsync<RunSnapshot>())!;
    Check((await client.PostAsJsonAsync("api/runs", new { revision = saved.Document.Revision, nodeId = waitNodeId })).StatusCode == HttpStatusCode.BadRequest, "Overlapping runs rejected server-side");
    var editWhileRunning = await client.PutAsJsonAsync("api/workflow", saved.Document);
    Check(editWhileRunning.StatusCode == HttpStatusCode.Conflict, $"Editing locked while execution owns snapshot ({editWhileRunning.StatusCode}; run {run.Status})");
    await client.PostAsync($"api/runs/{run.Id}/cancel", null);
    for (var i = 0; i < 100; i++) { await Task.Delay(50); run = (await client.GetFromJsonAsync<RunSnapshot>("api/runs/current"))!; if (run.Status != "running") break; }
    Check(run.Status == "cancelled", "External-program response wait supports cancellation without launching a process");
    var history = await client.GetFromJsonAsync<HistoryResponse>("api/runs/history");
    Check(history!.Entries.Any(entry => entry.FailedNode == "Orders" && entry.Error!.Contains("missing.xlsx")) &&
        history.Entries.All(entry => entry.RecordPreviews is null),
        "Later runs retain the earlier connector failure without retaining record previews");
    (await client.PutAsJsonAsync("api/runs/history/preferences", new { keepRecordPreviews = true })).EnsureSuccessStatusCode();
    var blankResponse = await client.PostAsync("api/project/new", null);
    blankResponse.EnsureSuccessStatusCode();
    var blank = (await blankResponse.Content.ReadFromJsonAsync<WorkflowDocument>())!;
    Check(blank.Components.Count == 0 && blank.Graph.Nodes.Count == 0, "New projects start with a blank workflow");

    var portableWorkflow = apiFixture.Copy();
    portableWorkflow.Revision = blank.Revision;
    portableWorkflow.Components.Single(component => component.Type == "start").Settings =
        startDefinition.WriteSettings(new StartSettings { Recurring = false });
    var previewProjectResponse = await client.PutAsJsonAsync("api/project", new
    {
        path = Path.Combine(scratch, "preview-test.inco"),
        document = portableWorkflow
    });
    previewProjectResponse.EnsureSuccessStatusCode();
    portableWorkflow = (await previewProjectResponse.Content.ReadFromJsonAsync<SaveResult>())!.Document;
    (await client.PostAsJsonAsync("api/runs", new { revision = portableWorkflow.Revision })).EnsureSuccessStatusCode();
    for (var i = 0; i < 100; i++) { await Task.Delay(50); run = (await client.GetFromJsonAsync<RunSnapshot>("api/runs/current"))!; if (run.Status != "running") break; }
    Check(run.Status == "completed", "The preview retention workflow completes");
    history = await client.GetFromJsonAsync<HistoryResponse>("api/runs/history");
    Check(history!.Entries[0].RecordPreviews is { Count: > 0 }, "The preview retention choice applies to later runs");
    (await client.PutAsJsonAsync("api/runs/history/preferences", new { keepRecordPreviews = false })).EnsureSuccessStatusCode();
    history = await client.GetFromJsonAsync<HistoryResponse>("api/runs/history");
    await using var reloadedHistory = new RunCoordinator(Path.Combine(scratch, ".simbridge-run-history.json"));
    Check(history!.Entries.All(entry => entry.RecordPreviews is null) &&
        reloadedHistory.History().Entries.Length == history.Entries.Length,
        "Turning off previews clears them while saved run metadata survives restart");
    const string updatedRequirements = "packaging==24.2";
    (await client.PutAsJsonAsync("api/python-environment/requirements", new { content = updatedRequirements })).EnsureSuccessStatusCode();
    var portableProject = Path.Combine(scratch, "shared-project", "orders.inco");
    (await client.PutAsJsonAsync("api/project", new { path = portableProject, document = portableWorkflow, requirements = "packaging==20.0" })).EnsureSuccessStatusCode();
    var recipient = new WorkflowRepository(Path.Combine(scratch, "recipient"));
    var shared = recipient.Open(portableProject);
    Check(shared.Requirements == updatedRequirements && shared.ProjectId is not null,
        "A new project embeds its requirements and a stable ID and uses its own folder");

    var receivedProject = Path.Combine(Path.GetDirectoryName(portableProject)!, "received.inco");
    File.Copy(portableProject, receivedProject);
    portableProject = receivedProject;
    (await client.PostAsJsonAsync("api/project/open", new { path = portableProject })).EnsureSuccessStatusCode();
    var opened = await client.GetFromJsonAsync<WorkflowDocument>("api/workflow");
    Check((await client.PostAsJsonAsync("api/runs", new { revision = opened!.Revision })).StatusCode == HttpStatusCode.Forbidden,
        "An opened project cannot run before a trust decision");
    (await client.PutAsJsonAsync("api/project/trust", new { trusted = false })).EnsureSuccessStatusCode();
    Check((await client.PostAsJsonAsync("api/wsdl/download", new { url = "" })).StatusCode == HttpStatusCode.Forbidden &&
          (await client.PostAsJsonAsync("api/connector-settings/test/preview", new { })).StatusCode == HttpStatusCode.Forbidden &&
          (await client.GetAsync("api/python-environment")).StatusCode == HttpStatusCode.Forbidden,
        "Review blocks network imports, executable previews, and Python runtime access");
    (await client.PutAsJsonAsync("api/project/trust", new { trusted = true })).EnsureSuccessStatusCode();
    var environment = await (await client.PostAsJsonAsync("api/python-environment/setup",
        new { sourceInterpreter = AppPaths.PythonExecutablePath })).Content.ReadFromJsonAsync<PythonEnvironmentStatus>();
    var projectFolder = Path.GetDirectoryName(portableProject)!;
    Check(environment is { Ready: true } && environment.EnvironmentPath == Path.Combine(projectFolder, ".venv") &&
        !File.Exists(Path.Combine(projectFolder, "requirements.txt")),
        "Creating a Python environment puts .venv beside the project and leaves requirements embedded");
    const string nextRequirements = "packaging==25.0";
    (await client.PutAsJsonAsync("api/python-environment/requirements", new { content = nextRequirements })).EnsureSuccessStatusCode();
    var updated = IncoProject.Parse(File.ReadAllText(portableProject));
    Check(updated.Requirements == nextRequirements && updated.ProjectId == shared.ProjectId,
        "Saving requirements updates only the project manifest and preserves its ID");
    (await client.PostAsJsonAsync("api/runs", new { revision = opened.Revision })).EnsureSuccessStatusCode();
    var portableOutput = AppPaths.Resolve("orders.json", projectFolder);
    for (var attempt = 0; attempt < 50 && !File.Exists(portableOutput); attempt++) await Task.Delay(100);
    Check(File.Exists(portableOutput), "A reopened project reads its configured workbook and writes beside its own .inco file");
    using (AppPaths.UseProject(projectFolder))
    {
        var script = new TypeScriptConnector(new ConnectorInstance
        {
            Id = "portable-script", ConnectorType = "typescript",
            Settings = new TypeScriptSettings { Script = """const value: number = 1; output_table = [{ value }];""" }
        });
        var result = await script.FetchDataAsync(CancellationToken.None);
        Check(result["table"]![0]!["value"]!.GetValue<int>() == 1,
            "The TypeScript runtime works outside the application source directory");
    }

    Console.WriteLine("All integration checks passed. Isolated fixture: " + scratch);
}
finally { await host.App.StopAsync(); await host.App.DisposeAsync(); }

static void Check(bool condition, string description) { if (!condition) throw new Exception("FAILED: " + description); Console.WriteLine("PASS: " + description); }

static ConnectorPipelineSettings OrdersPipeline() => new()
{
    SavedThrough = 4,
    Validation = new() { Columns = [new("Order", "string", false)], Schema = "{}" }
};

internal sealed record HistoryResponse(RunHistoryEntry[] Entries, bool KeepRecordPreviews);
