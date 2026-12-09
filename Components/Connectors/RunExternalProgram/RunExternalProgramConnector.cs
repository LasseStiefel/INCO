using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;

namespace SimBridge;

public interface IRunExternalProgramActions
{
    long? GetResponseBaseline();
    long? StartProgram(bool waitForResponse);
    Task WaitForResponseAsync(long? baseline, CancellationToken token);
    Task<JsonArray> ReadPipelineResponseAsync(long? baseline, CancellationToken token);
}

public sealed class RunExternalProgramConnector(ConnectorInstance config)
    : ConnectorBase<RunExternalProgramSettings>(config), IRunExternalProgramActions
{
    internal const string ResponseFileRequired = "Choose a response file path when Wait for response file is enabled.";

    public override string TypeName => "run_external_program";
    public override JsonObject FetchJson() => new()
    {
        ["table"] = new JsonArray(new JsonObject
        {
            ["connector"] = Name,
            ["program_path"] = Settings.ProgramPath,
            ["argument_file_path"] = Settings.ArgumentFilePath,
            ["response_file_path"] = Settings.ResponseFilePath
        })
    };

    public long? GetResponseBaseline()
    {
        var file = ResolveResponseFile();
        return File.Exists(file) ? new FileInfo(file).LastWriteTimeUtc.Ticks : null;
    }

    public long? StartProgram(bool waitForResponse)
    {
        var programPath = AppPaths.Resolve(Settings.ProgramPath);
        var argumentFile = AppPaths.Resolve(Settings.ArgumentFilePath);
        if (string.IsNullOrWhiteSpace(programPath)) throw new InvalidOperationException("Program path is not configured.");
        if (!File.Exists(programPath)) throw new FileNotFoundException($"Program was not found: {programPath}");
        if (!string.IsNullOrWhiteSpace(Settings.ArgumentFilePath) && !File.Exists(argumentFile))
            throw new FileNotFoundException($"Program argument file was not found: {argumentFile}");

        var baseline = waitForResponse ? GetResponseBaseline() : null;
        Process.Start(new ProcessStartInfo(programPath)
        {
            UseShellExecute = true,
            WorkingDirectory = AppPaths.ProjectDirectory,
            Arguments = string.IsNullOrWhiteSpace(Settings.ArgumentFilePath) ? "" : $"\"{argumentFile}\""
        });
        return baseline;
    }

    public async Task WaitForResponseAsync(long? baseline, CancellationToken token) =>
        _ = JsonStore.ValidateTable(await WaitForPayloadAsync(baseline, token));

    public async Task<JsonArray> ReadPipelineResponseAsync(long? baseline, CancellationToken token)
    {
        var payload = await WaitForPayloadAsync(baseline, token);
        return ConnectorPipeline.InputRows(TypeName, payload);
    }

    public override Task<JsonArray> FetchPipelineInputAsync(WorkflowData input, CancellationToken token) =>
        ReadPipelineResponseAsync(StartProgram(waitForResponse: true), token);

    private async Task<JsonNode?> WaitForPayloadAsync(long? baseline, CancellationToken token)
    {
        var file = ResolveResponseFile();
        var timeout = TimeSpan.FromMinutes(Math.Clamp(Settings.ResponseTimeoutMinutes, 1, 10080));
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            token.ThrowIfCancellationRequested();
            if (File.Exists(file))
            {
                var info = new FileInfo(file);
                if (baseline is null || info.LastWriteTimeUtc.Ticks > baseline.Value)
                {
                    return JsonNode.Parse(await File.ReadAllTextAsync(file, token));
                }
            }
            await Task.Delay(500, token);
        }
        throw new TimeoutException($"Program did not update the response file within {timeout.TotalMinutes:0.##} minute(s): {file}");
    }

    private string ResolveResponseFile()
    {
        if (string.IsNullOrWhiteSpace(Settings.ResponseFilePath))
            throw new InvalidOperationException(ResponseFileRequired);
        return AppPaths.Resolve(Settings.ResponseFilePath);
    }
}

public sealed class RunExternalProgramConnectorDefinition : ConnectorDefinition<RunExternalProgramSettings>
{
    public override bool AcceptsData => false;
    public override string Type => "run_external_program";
    public override string DisplayName => "Run External Program";
    public override string HelpText => "Launch a program with an optional argument file. To wait for a JSON response, enable Wait for response file and enter the file path.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[]
    {
        new ConfigField("program_path", "Program path", FieldKind.File, true, FileFilter: "Executable files (*.exe)|*.exe|All files (*.*)|*.*"),
        new ConfigField("argument_file_path", "Argument file (optional)", FieldKind.File),
        new ConfigField("response_file_path", "Response file path", FieldKind.File, Placeholder: "Required when waiting for a response file", FileFilter: "JSON files (*.json)|*.json|All files (*.*)|*.*"),
        new ConfigField("response_timeout_minutes", "Response timeout (minutes)", FieldKind.Integer)
    };
    public override IReadOnlyList<FlowAction> Actions { get; } = new[]
    {
        new FlowAction("fetch_to_json", "Describe program", false, FlowDataBehavior.Source),
        new FlowAction("start_program", "Run external program"),
        new FlowAction("wait_for_response", "Wait for response file", DataBehavior: FlowDataBehavior.Source)
    };
    public override ConnectorBase Create(ConnectorInstance instance) => new RunExternalProgramConnector(instance);
}
