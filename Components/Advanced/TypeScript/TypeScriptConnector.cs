using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IncoConnector;

public sealed class TypeScriptConnector(ConnectorInstance config) : ConnectorBase<TypeScriptSettings>(config)
{
    private const string Runner = """
        const fs = require('node:fs');
        const path = require('node:path');
        const { createRequire } = require('node:module');
        const projectRequire = createRequire(path.resolve('package.json'));
        const ts = require(process.argv[1]);
        const request = JSON.parse(fs.readFileSync(0, 'utf8'));
        const logger = (...args) => process.stderr.write(args.map(String).join(' ') + '\n');
        console.log = logger;
        console.info = logger;
        console.warn = logger;
        (async () => {
          const source = `let output_table: any = undefined;\n${request.script}\nreturn output_table;`;
          const compiled = ts.transpileModule(`async function workflow(input_table: any, input_sources: any) {\n${source}\n}`, {
            compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
            reportDiagnostics: true,
          });
          const errors = (compiled.diagnostics || []).filter(d => d.category === ts.DiagnosticCategory.Error);
          if (errors.length) throw new Error(ts.formatDiagnosticsWithColorAndContext(errors, {
            getCanonicalFileName: name => name, getCurrentDirectory: () => process.cwd(), getNewLine: () => '\n',
          }));
          const workflow = new Function('require', `${compiled.outputText}\nreturn workflow;`)(projectRequire);
          const table = await workflow(request.input_table, request.input_sources);
          process.stdout.write(JSON.stringify({ table: table ?? request.input_table }));
        })().catch(error => { logger(error.stack || error); process.exitCode = 1; });
        """;

    public override string TypeName => "typescript";
    public override TimeSpan OperationTimeout => TimeSpan.FromSeconds(Math.Clamp(Settings.TimeoutSeconds, 1, 86400));
    public override JsonObject FetchJson() => FetchDataAsync(CancellationToken.None).GetAwaiter().GetResult();
    public override Task<JsonObject> FetchDataAsync(CancellationToken token) => RunAsync(new WorkflowData(), token);

    public override async Task<ComponentExecutionResult> ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
    {
        if (step.Action != "fetch_to_json") return await base.ExecuteAsync(step, nodeId, input, token);
        var payload = await RunAsync(input, token);
        return new(WorkflowData.From(nodeId, payload), $"TypeScript produced {payload["table"]!.AsArray().Count} row(s) in memory.");
    }

    private async Task<JsonObject> RunAsync(WorkflowData input, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(Settings.Script)) throw new InvalidOperationException("TypeScript script is empty.");
        if (Settings.TimeoutSeconds < 1) throw new InvalidOperationException("TypeScript timeout must be at least one second.");
        var sources = new JsonObject();
        foreach (var (id, payload) in input.Inputs)
            sources[id] = payload.DeepClone();
        var selected = input.Inputs.Count == 1
            ? input.Inputs.Values.Single()["table"]!.DeepClone()
            : new JsonArray();
        var request = new JsonObject { ["script"] = Settings.Script, ["input_table"] = selected, ["input_sources"] = sources };
        var compiler = FindCompiler();
        if (compiler is null) throw new InvalidOperationException("TypeScript runtime is unavailable. Install frontend dependencies with npm --prefix frontend ci.");
        using var process = new Process { StartInfo = new ProcessStartInfo("node")
        {
            WorkingDirectory = AppPaths.BaseDirectory, UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        } };
        process.StartInfo.ArgumentList.Add("-e");
        process.StartInfo.ArgumentList.Add(Runner);
        process.StartInfo.ArgumentList.Add(compiler);
        foreach (var (name, value) in SystemVariables.Read()) process.StartInfo.Environment[name] = value;
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception ex) { throw new InvalidOperationException("Node.js is required to run TypeScript components.", ex); }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(Settings.TimeoutSeconds));
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.StandardInput.WriteAsync(request.ToJsonString().AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            var output = await stdout;
            var error = await stderr;
            if (process.ExitCode != 0) throw new InvalidOperationException($"TypeScript process failed: {error.Trim()}");
            if (!string.IsNullOrWhiteSpace(error)) LogSink?.Invoke($"{Name}: {error.Trim()}");
            return JsonStore.ValidateTable(JsonNode.Parse(output));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException($"TypeScript process exceeded the {Settings.TimeoutSeconds}-second timeout."); }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    private static string? FindCompiler()
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "runtime", "typescript", "typescript.js");
        if (File.Exists(bundled)) return bundled;
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var development = Path.Combine(directory.FullName, "frontend", "node_modules", "typescript", "lib", "typescript.js");
            if (File.Exists(development)) return development;
        }
        return null;
    }
}

public sealed class TypeScriptConnectorDefinition : ConnectorDefinition<TypeScriptSettings>
{
    public override ComponentCategory Category => ComponentCategory.Advanced;
    public override string Type => "typescript";
    public override string DisplayName => "TypeScript";
    public override string HelpText => "Run TypeScript or JavaScript on an incoming table. Use input_sources for multiple inputs and assign output_table to send rows onward. System Variables are available through process.env.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[]
    {
        new ConfigField("script", "TypeScript script", FieldKind.Multiline, true),
        new ConfigField("timeout_seconds", "Timeout (seconds)", FieldKind.Integer)
    };
    public override IReadOnlyList<FlowAction> Actions { get; } = new[]
    {
        new FlowAction("fetch_to_json", "Run TypeScript", DataBehavior: FlowDataBehavior.Transform)
    };
    public override ConnectorBase Create(ConnectorInstance instance) => new TypeScriptConnector(instance);
}
