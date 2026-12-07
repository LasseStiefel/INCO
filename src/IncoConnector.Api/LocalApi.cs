using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using IncoConnector.Application;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;

namespace IncoConnector.Api;

public sealed record LocalHost(WebApplication App, string LaunchUrl);

public static class LocalApi
{
    public static async Task<LocalHost> StartAsync(string? webRoot = null, int port = 0, string? sessionToken = null,
        WorkflowRepository? workflowRepository = null)
    {
        Directory.CreateDirectory(AppPaths.UserDirectory);
        var token = sessionToken ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        webRoot ??= Path.Combine(AppContext.BaseDirectory, "wwwroot");
        if (!Directory.Exists(webRoot)) webRoot = Path.Combine(Directory.GetCurrentDirectory(), "frontend", "dist");
        if (!File.Exists(Path.Combine(webRoot, "index.html"))) throw new InvalidOperationException("Frontend is not built. Run npm ci and npm run build in frontend first.");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory, WebRootPath = webRoot });
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddSingleton(workflowRepository ?? new WorkflowRepository());
        builder.Services.AddSingleton(_ => new RunCoordinator(LocalFile(".inco-run-history.json")));
        builder.Services.AddSingleton<ConnectorSamples>();
        builder.Services.AddSingleton<StartSchedule>();
        builder.Services.AddSingleton(new SemaphoreSlim(1));
        builder.Services.AddSingleton<PythonEnvironmentService>();
        builder.Services.AddHostedService<StartScheduler>();
        builder.Services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(o => o.Limits.MaxRequestBodySize = 4 * 1024 * 1024);
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'";
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.Headers.CacheControl = "no-store";
                var origin = context.Request.Headers.Origin.ToString();
                if ((origin.Length > 0 && origin != $"http://{context.Request.Host}") || context.Request.Headers["X-Inco-Session"] != token)
                { context.Response.StatusCode = 401; return; }
                if (HttpMethods.IsPost(context.Request.Method) && context.Request.Path.StartsWithSegments("/api/connector-settings") &&
                    context.Request.Path.Value!.EndsWith("/sample", StringComparison.Ordinal) &&
                    context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
                    size.MaxRequestBodySize = 32 * 1024 * 1024;
            }
            try
            {
                var path = context.Request.Path.Value?.ToLowerInvariant() ?? "";
                var runtimeRequest = HttpMethods.IsPost(context.Request.Method) &&
                    (path.TrimEnd('/') is "/api/runs" or "/api/wsdl/download" or "/api/gate/evaluate" ||
                     path.StartsWith("/api/connector-settings/") ||
                     path.StartsWith("/api/python-environment/"));
                var serialize = runtimeRequest || (!HttpMethods.IsGet(context.Request.Method) &&
                    (path.StartsWith("/api/project") || path.StartsWith("/api/python-environment/") ||
                     path.TrimEnd('/') == "/api/workflow"));
                var operations = context.RequestServices.GetRequiredService<SemaphoreSlim>();
                if (serialize) await operations.WaitAsync(context.RequestAborted);
                try
                {
                    var repository = context.RequestServices.GetRequiredService<WorkflowRepository>();
                    var (dataRoot, projectFolder) = repository.RuntimePaths;
                    using var project = AppPaths.UseProject(dataRoot, projectFolder);
                    if (HttpMethods.IsPost(context.Request.Method) && path.TrimEnd('/') == "/api/runs" && repository.IsJsonWorkflow)
                    {
                        await Error(context, 403, "Save this JSON workflow as an .inco project before running it.");
                        return;
                    }
                    if (runtimeRequest && repository.TrustState != "trusted")
                    {
                        await Error(context, 403, "This workflow is in review mode. Go to Settings to trust it before using a runtime.");
                        return;
                    }
                    await next();
                }
                finally { if (serialize) operations.Release(); }
            }
            catch (RevisionConflictException ex) { await Error(context, 409, ex.Message); }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or JsonException or ArgumentException or TimeoutException)
            { await Error(context, 400, ex.Message); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { await Error(context, 400, ex.Message); }
        });
        app.MapGet("/api/catalog", () => ConnectorRegistry.ListDefinitions().Select(d => new
        {
            d.Type, d.DisplayName, Category = d.Category.ToString().ToLowerInvariant(), d.HelpText, d.EditorKind, d.DefaultOutputPath, d.AcceptsData, d.ProducesData,
            d.Fields, d.Actions,
            Defaults = d.WriteSettings(d.CreateDefaultSettings())
        }));
        app.MapGet("/api/workspace", (WorkflowRepository repository) => new
        {
            path = AppPaths.BaseDirectory,
            projectPath = repository.ProjectPath,
            projectFolder = repository.ProjectPath is not null ? AppPaths.ProjectDirectory : null,
            projectId = repository.ProjectId
        });
        app.MapGet("/api/workspace/resolve-path", (string path, string? kind) => new
        {
            path = kind switch
            {
                "data" => JsonFiddlerConnector.ResolveDataFile(path),
                "pdf" => CreatePdfComponent.ResolvePdfPath(path),
                _ => AppPaths.Resolve(path)
            }
        });
        app.MapGet("/api/workflow", (WorkflowRepository repository) => repository.Get());
        app.MapGet("/api/project", (WorkflowRepository repository) => new
        {
            path = repository.ProjectPath, isJsonWorkflow = repository.IsJsonWorkflow,
            requiredSystemVariables = repository.RequiredSystemVariables,
            availableSystemVariables = AvailableVariables(repository.RequiredSystemVariables)
        });
        var draftGate = new object();
        var draftDirectory = LocalFile(".inco-recovery");
        string DraftPath(Guid id) => Path.Combine(draftDirectory, id.ToString("N") + ".json");
        app.MapGet("/api/project/draft", (Guid? exclude) =>
        {
            lock (draftGate)
            {
                if (!Directory.Exists(draftDirectory)) return Results.Text("null", "application/json");
                var latest = new DirectoryInfo(draftDirectory).EnumerateFiles("*.json")
                    .Where(file => file.FullName != (exclude is Guid id ? DraftPath(id) : null))
                    .OrderByDescending(file => file.LastWriteTimeUtc).FirstOrDefault();
                return latest is null ? Results.Text("null", "application/json")
                    : Results.Json(ReadPreference<UnsavedDraft?>(latest.FullName, null));
            }
        });
        app.MapPut("/api/project/draft/{id:guid}", (Guid id, DraftRequest request) =>
        {
            lock (draftGate)
            {
                WritePreference(DraftPath(id), new UnsavedDraft(id, request.Path, request.Document, DateTimeOffset.UtcNow));
                foreach (var old in new DirectoryInfo(draftDirectory).EnumerateFiles("*.json")
                    .OrderByDescending(file => file.LastWriteTimeUtc).Skip(5)) old.Delete();
                return Results.NoContent();
            }
        });
        app.MapDelete("/api/project/draft/{id:guid}", (Guid id) =>
        {
            lock (draftGate) if (Directory.Exists(draftDirectory)) File.Delete(DraftPath(id));
            return Results.NoContent();
        });
        app.MapGet("/api/project/recent", (WorkflowRepository repository) => repository.RecentProjects.Select(path => new
        {
            path, name = Path.GetFileName(path), folder = Path.GetDirectoryName(path)
        }));
        app.MapGet("/api/project/startup", (WorkflowRepository repository) => new { choice = repository.StartupChoice });
        app.MapPut("/api/project/startup", (StartupRequest request, WorkflowRepository repository) =>
        {
            repository.StartupChoice = request.Choice;
            return new { request.Choice };
        });
        app.MapGet("/api/project/variables", (WorkflowRepository repository) =>
        {
            var required = repository.RequiredSystemVariables;
            return new { required, missing = required.Except(AvailableVariables(required), StringComparer.Ordinal).ToArray() };
        });
        app.MapPost("/api/project/new", (WorkflowRepository repository, RunCoordinator runs) =>
        {
            if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before creating a project.");
            repository.New();
            runs.ClearCurrent();
            return Results.Ok(repository.Get());
        });
        app.MapPost("/api/project/example", (WorkflowRepository repository, RunCoordinator runs) =>
        {
            if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before opening an example.");
            var example = repository.NewExample();
            runs.ClearCurrent();
            return example;
        });
        app.MapGet("/api/project/trust", (WorkflowRepository repository) => new { state = repository.TrustState });
        app.MapPut("/api/project/trust", (TrustRequest request, WorkflowRepository repository, RunCoordinator runs) =>
        {
            lock (runs)
            {
                if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before changing trust.");
                repository.SetTrust(request.Trusted);
                return Results.Ok(new { state = repository.TrustState });
            }
        });
        app.MapPost("/api/project/open", (ProjectPathRequest request, WorkflowRepository repository, RunCoordinator runs) =>
        {
            lock (runs)
            {
                if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before opening a project.");
                var project = repository.Open(request.Path);
                runs.ClearCurrent();
                var isJsonWorkflow = repository.IsJsonWorkflow;
                return Results.Ok(new { document = repository.Get(), project, isJsonWorkflow, missingSystemVariables = project.RequiredSystemVariables.Where(name => string.IsNullOrEmpty(SystemVariables.Resolve(name))).ToArray() });
            }
        });
        app.MapPut("/api/project", (ProjectSaveRequest request, WorkflowRepository repository, RunCoordinator runs) =>
        {
            if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before saving a project.");
            var saved = repository.SaveProject(request.Document, request.Path, request.SeparateCopy);
            return Results.Ok(new { document = saved.Document, diagnostics = saved.Diagnostics, projectPath = request.SeparateCopy ? Path.GetFullPath(request.Path) : repository.ProjectPath,
                requiredSystemVariables = IncoProject.FindSystemVariables(saved.Document), availableSystemVariables = AvailableVariables(IncoProject.FindSystemVariables(saved.Document)) });
        });
        app.MapGet("/api/connector-settings/{id}", (string id, ConnectorSamples samples, RunCoordinator runs) =>
            new { Sample = samples.Info(id), Latest = runs.GetConnectorPreview(id) });
        app.MapPost("/api/connector-settings/{id}/sample", async (string id, ConnectorSampleRequest request,
            ConnectorSamples samples, RunCoordinator runs, CancellationToken token) =>
        {
            RequirePipelineConnector(id, request.Component);
            if (request.LatestRunAt is { } latestRunAt)
                return samples.Save(id, "Latest run", GetCachedRun(runs, id, latestRunAt).Rows);
            if (request.FileJson is { } fileJson)
            {
                var file = JsonNode.Parse(fileJson) ?? throw new InvalidOperationException("Select a JSON file with sample data.");
                var source = Path.GetFileName(request.FileName ?? "Sample file");
                return samples.Save(id, source, ConnectorPipeline.InputRows(request.Component.Type, file));
            }
            var input = request.Input is null ? new WorkflowData() :
                WorkflowData.From(string.IsNullOrWhiteSpace(request.SourceId) ? "sample" : request.SourceId, JsonStore.ValidateTable(request.Input));
            var settings = ConnectorRegistry.GetDefinition(request.Component.Type).ReadSettings(request.Component.Settings);
            if (settings is SqlSettings { OperationMode: "write" } or ApiSettings { OperationMode: "write" })
                throw new InvalidOperationException("Live samples are unavailable in Write mode. Use a saved sample or run the workflow.");
            var rows = await runs.FetchConnectorSampleAsync(request.Component, input, token);
            token.ThrowIfCancellationRequested();
            return samples.Save(id, "Fetched data", rows);
        });
        app.MapPost("/api/connector-settings/{id}/preview", async (string id, ConnectorPreviewRequest request, ConnectorSamples samples,
            RunCoordinator runs, CancellationToken token) =>
        {
            RequirePipelineConnector(id, request.Component);
            if (request.Through is < 0 or > 4) throw new InvalidOperationException("Choose a connector settings tab.");
            var rows = request.LatestRunAt is { } latestRunAt
                ? GetCachedRun(runs, id, latestRunAt).Rows
                : samples.Get(id)?.Rows ?? throw new InvalidOperationException("Fetch data or select a sample file first.");
            var preview = await ConnectorPipeline.EvaluateAsync(request.Component.Type, rows,
                request.Component.Pipeline ?? new(), request.Through, token, describe: request.Describe);
            return preview.Preview;
        });
        var themePath = Path.Combine(AppPaths.UserDirectory, "theme.txt");
        var appearancePath = Path.Combine(AppPaths.UserDirectory, "appearance.json");
        var appearanceGate = new object();
        AppearanceRequest ReadAppearance() => ReadPreference(appearancePath, new AppearanceRequest(
            File.Exists(themePath) && File.ReadAllText(themePath).Trim() is var theme && theme is "light" or "dark" ? theme : "system", 100));
        app.MapGet("/api/user-theme", () => { lock (appearanceGate) return ReadAppearance(); });
        app.MapPut("/api/user-theme", (AppearanceRequest request) =>
        {
            if (request.Theme is not (null or "system" or "light" or "dark"))
                throw new InvalidDataException("Choose System, Light, or Dark.");
            if (request.Scale is < 80 or > 130)
                throw new InvalidDataException("Choose a UI scale between 80 and 130 percent.");
            lock (appearanceGate)
            {
                var old = ReadAppearance();
                var merged = new AppearanceRequest(request.Theme ?? old.Theme, request.Scale ?? old.Scale);
                WritePreference(appearancePath, merged);
                return merged;
            }
        });
        var layoutPath = LocalFile(".inco-layout.json");
        app.MapGet("/api/layout", () => ReadPreference(layoutPath, new LayoutRequest()));
        app.MapPut("/api/layout", (LayoutRequest layout) =>
        {
            layout = new(Math.Clamp(layout.PaletteWidth, 210, 480), Math.Clamp(layout.InspectorWidth, 260, 640), layout.ShowLogs);
            WritePreference(layoutPath, layout);
            return layout;
        });
        var viewPreferencesPath = LocalFile(".inco-view-preferences.json");
        var viewPreferencesGate = new object();
        ViewPreferencesRequest ReadViewPreferences()
        {
            var preferences = File.Exists(viewPreferencesPath) ? JsonStore.ReadJsonFile(viewPreferencesPath) as JsonObject : null;
            bool? ReadFlag(string key) => preferences?[key] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;
            return new(ReadFlag("snapToNode"), ReadFlag("snapToGrid"), ReadFlag("connectorSettingsModal") ?? true);
        }
        app.MapGet("/api/view-preferences", () =>
        {
            lock (viewPreferencesGate) return ReadViewPreferences();
        });
        app.MapPut("/api/view-preferences", (ViewPreferencesRequest request) =>
        {
            lock (viewPreferencesGate)
            {
                var current = ReadViewPreferences();
                var preferences = new ViewPreferencesRequest(request.SnapToNode ?? current.SnapToNode, request.SnapToGrid ?? current.SnapToGrid, request.ConnectorSettingsModal ?? current.ConnectorSettingsModal);
                var temporary = viewPreferencesPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    JsonStore.WriteJsonFile(temporary, new JsonObject { ["snapToNode"] = preferences.SnapToNode, ["snapToGrid"] = preferences.SnapToGrid, ["connectorSettingsModal"] = preferences.ConnectorSettingsModal });
                    File.Move(temporary, viewPreferencesPath, overwrite: true);
                }
                finally { File.Delete(temporary); }
                return preferences;
            }
        });
        app.MapPut("/api/workflow", (WorkflowDocument document, WorkflowRepository repository, RunCoordinator runs) =>
        {
            lock (runs)
            {
            if (runs.IsRunning) return Results.Conflict(new { message = "Stop the active run before saving changes." });
            return Results.Ok(repository.Save(document));
            }
        });
        app.MapPost("/api/wsdl/download", async (WsdlDownloadRequest request, CancellationToken token) =>
            new { xml = await WsdlDownload.Fetch(request.Url, token) });
        app.MapPost("/api/runs", (StartRun request, WorkflowRepository repository, RunCoordinator runs) =>
        {
            lock (runs)
            {
            var document = repository.Get();
            if (request.Revision != document.Revision) throw new RevisionConflictException();
            var subset = StartTriggers.Select(document, request.NodeId);
            var diagnostics = repository.Validate(subset, false);
            if (diagnostics.Count > 0) return Results.BadRequest(new { message = string.Join("\n", diagnostics.Select(d => d.Message)) });
            return Results.Ok(runs.Start(document, request.NodeId,
                (_, config) => repository.CaptureDataCheckerSchemaProposals(repository.Get().Revision, config)));
            }
        });
        app.MapGet("/api/runs/updates", (string? runId, long? after, bool? finished, RunCoordinator runs) =>
            runs.GetUpdate(runId, after ?? 0, finished ?? false) is { } update ? Results.Json(update) : Results.NoContent());
        app.MapGet("/api/diagnostics", (RunCoordinator runs) => new
        {
            version = typeof(LocalApi).Assembly.GetName().Version?.ToString(3),
            workspace = AppPaths.BaseDirectory,
            runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            pythonAvailable = File.Exists(AppPaths.PythonExecutablePath),
            workflowRunning = runs.IsRunning
        });
        app.MapDelete("/api/runs/history", (RunCoordinator runs) =>
        {
            runs.ClearHistory();
            return Results.NoContent();
        });
        app.MapGet("/api/runs/history", (RunCoordinator runs) =>
        {
            var (entries, keepRecordPreviews) = runs.History();
            return new { entries, keepRecordPreviews };
        });
        app.MapPut("/api/runs/history/preferences", (HistoryPreferencesRequest request, RunCoordinator runs) =>
        {
            runs.KeepRecordPreviews(request.KeepRecordPreviews);
            return Results.NoContent();
        });
        app.MapGet("/api/runs/current", (RunCoordinator runs) =>
            runs.Get() is { } run ? Results.Json(run) : Results.Text("null", "application/json"));
        app.MapGet("/api/start-schedule", (StartSchedule schedule) => Results.Json(schedule.Deadlines()));
        app.MapPost("/api/runs/{id}/breakpoints/{breakpointId}/resume", (string id, string breakpointId, RunCoordinator runs) => { runs.Resume(id, breakpointId); return Results.NoContent(); });
        app.MapPost("/api/runs/{id}/node-retries/{retryId}", (string id, string retryId, RunCoordinator runs) => { runs.RetryNode(id, retryId); return Results.NoContent(); });
        app.MapPut("/api/runs/{id}/node-retries/{retryId}/settings", (string id, string retryId,
            RetrySettingsRequest request, WorkflowRepository repository, RunCoordinator runs) =>
            runs.SaveRetrySettings(id, retryId, request.Revision, request.Component, request.Actions, request.Resume, repository));
        app.MapPost("/api/runs/{id}/cancel", (string id, RunCoordinator runs) => { runs.Cancel(id); return Results.NoContent(); });
        app.MapGet("/api/logs", (RunCoordinator runs) => runs.Logs());
        app.MapGet("/api/python-environment", async (PythonEnvironmentService environment, WorkflowRepository repository) =>
            repository.TrustState == "trusted" ? Results.Ok(await environment.Status())
                : Results.StatusCode(403));
        app.MapGet("/api/system-variables", () => SystemVariables.Read().Keys.Order(StringComparer.Ordinal).ToArray());
        app.MapGet("/api/system-variables/{name}/availability", (string name) =>
            new { available = AvailableVariables([name]).Length > 0 });
        app.MapPut("/api/system-variables/{name}", (string name, VariableRequest request) =>
        { SystemVariables.Update(values => values[name] = request.Value); return Results.NoContent(); });
        app.MapDelete("/api/system-variables/{name}", (string name) =>
        { SystemVariables.Update(values => values.Remove(name)); return Results.NoContent(); });
        app.MapPost("/api/python-environment/setup", async (EnvironmentSetupRequest request, PythonEnvironmentService environment, RunCoordinator runs, CancellationToken token) =>
        { if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before creating the Python environment."); return await environment.Setup(request.SourceInterpreter, token); });
        app.MapPost("/api/python-environment/recreate", async (EnvironmentSetupRequest request, PythonEnvironmentService environment, RunCoordinator runs, CancellationToken token) =>
        { if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before recreating the Python environment."); return await environment.Recreate(request.SourceInterpreter, token); });
        app.MapGet("/api/python-environment/requirements", (WorkflowRepository repository) => new { content = repository.GetRequirements() });
        app.MapPut("/api/python-environment/requirements", (RequirementsRequest request, WorkflowRepository repository, RunCoordinator runs) =>
        { if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before changing Python requirements."); repository.SaveRequirements(request.Content); return Results.NoContent(); });
        app.MapPost("/api/python-environment/sync", async (PythonEnvironmentService environment, RunCoordinator runs, CancellationToken token) =>
        { if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before changing Python packages."); return await environment.Sync(token); });
        app.MapPost("/api/python-environment/install", async (PackageRequest request, PythonEnvironmentService environment, RunCoordinator runs, CancellationToken token) =>
        { if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before changing Python packages."); return await environment.Install(request.Package, token); });
        app.MapPost("/api/python-environment/terminal", async (TerminalRequest request, PythonEnvironmentService environment, RunCoordinator runs, CancellationToken token) =>
        { if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before running Python environment commands."); return await environment.Terminal(request.Command, token); });
        app.MapGet("/api/data", () => ProjectJsonFiles()
            .Take(1000).Select(p => { var f = new FileInfo(p); return new { Name = ProjectRelativePath(p), f.Length, Modified = f.LastWriteTimeUtc }; }).ToArray());
        app.MapGet("/api/data/table-files", () => ProjectJsonFiles()
            .Where(IsTableFile).Take(1000).Select(ProjectRelativePath).ToArray());
        app.MapPost("/api/data-checker/schema/infer", (SchemaSampleRequest request) => new { Schema = InferSchema(request.Name) });
        app.MapPost("/api/gate/evaluate", async (GateSettings settings, CancellationToken token) =>
            await new GateConnector(new ConnectorInstance { ConnectorType = "gate", Name = "Gate preview", Settings = settings }).EvaluateAsync(token));
        app.MapGet("/api/data/content", (string name, int? offset, int? limit) => ReadData(name, offset ?? 0, limit ?? 100));
        app.MapPost("/api/data/rename", (FileMoveRequest request, RunCoordinator runs) => MoveDataFile(request, runs, false));
        app.MapPost("/api/data/duplicate", (FileMoveRequest request, RunCoordinator runs) => MoveDataFile(request, runs, true));
        app.MapDelete("/api/data/file", (string name, RunCoordinator runs) =>
        {
            lock (runs)
            {
                if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before changing data files.");
                File.Delete(RequireEditableTableFile(name));
                return Results.NoContent();
            }
        });
        app.MapPut("/api/data/row", (RowEditRequest request, RunCoordinator runs) =>
        {
            lock (runs)
            {
                if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before editing rows.");
                var path = RequireEditableTableFile(request.Name);
                if (new FileInfo(path).LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) != request.ModifiedTicks)
                    throw new InvalidOperationException("This file changed since you opened it. Refresh before saving.");
                var payload = JsonStore.ValidateTable(JsonStore.ReadJsonFile(path));
                var rows = payload["table"]!.AsArray();
                if (request.Index < 0 || request.Index >= rows.Count)
                    throw new InvalidOperationException("Row index is out of range.");
                var row = request.Row ?? throw new InvalidOperationException("A row must be a JSON object.");
                var original = rows[request.Index]!.AsObject();
                if (original.Count != row.Count || original.Any(cell => !row.ContainsKey(cell.Key)))
                    throw new InvalidOperationException("Keep the same column names when editing a row.");
                rows[request.Index] = row.DeepClone();
                WriteTableAtomically(path, payload);
                return Results.NoContent();
            }
        });
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(webRoot) });
        app.MapFallbackToFile("index.html");
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new LocalHost(app, address + "/#session=" + token);
    }

    private static object ReadData(string name, int offset, int limit)
    {
        var path = JsonFiddlerConnector.ResolveDataFile(name);
        if (!File.Exists(path)) return new { Name = name, Missing = true, Total = 0, Table = (JsonNode?[]?)null, Raw = "", Modified = (DateTime?)null };
        var info = new FileInfo(path);
        if (info.Length > 8 * 1024 * 1024) throw new InvalidOperationException("Preview is limited to files up to 8 MB. Open larger artifacts externally.");
        var raw = File.ReadAllText(path);
        JsonArray? rows;
        try { rows = JsonStore.ValidateTable(JsonNode.Parse(raw))["table"]!.AsArray(); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or JsonException) { rows = null; }
        return new
        {
            Name = name, Missing = false, Total = rows?.Count ?? 0,
            Table = rows?.Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 1, 200)).ToArray(),
            Raw = raw.Length > 64000 ? raw[..64000] + "\n…preview truncated" : raw,
            Modified = info.LastWriteTimeUtc,
            ModifiedTicks = info.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)
        };
    }
    private static bool IsTableFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length > 8 * 1024 * 1024) return false;
            JsonStore.ValidateTable(JsonStore.ReadJsonFile(path));
            return true;
        }
        catch { return false; }
    }
    private static string RequireEditableTableFile(string name)
    {
        var path = JsonFiddlerConnector.ResolveDataFile(name);
        if (!File.Exists(path)) throw new FileNotFoundException("Data file was not found.");
        if (!IsTableFile(path)) throw new InvalidOperationException("Only table JSON files up to 8 MB can be edited here.");
        return path;
    }
    private static object MoveDataFile(FileMoveRequest request, RunCoordinator runs, bool duplicate)
    {
        lock (runs)
        {
            if (runs.IsRunning) throw new InvalidOperationException("Stop the active workflow before changing data files.");
            var source = RequireEditableTableFile(request.Name);
            var target = JsonFiddlerConnector.ResolveDataFile(request.NewName);
            if (File.Exists(target)) throw new IOException("A file with that name already exists.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (duplicate) File.Copy(source, target);
            else File.Move(source, target);
            return new { Name = ProjectRelativePath(target) };
        }
    }
    private static void WriteTableAtomically(string path, JsonObject payload)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            JsonStore.WriteJsonFile(temporary, JsonStore.ValidateTable(payload));
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private static T ReadPreference<T>(string path, T fallback) =>
        File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? fallback : fallback;

    private static void WritePreference<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(value));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static string ProjectRelativePath(string path) =>
        Path.GetRelativePath(AppPaths.BaseDirectory, path).Replace(Path.DirectorySeparatorChar, '/');

    private static IEnumerable<string> ProjectJsonFiles()
    {
        if (!Directory.Exists(AppPaths.BaseDirectory)) return [];
        return new System.IO.Enumeration.FileSystemEnumerable<string>(
            AppPaths.BaseDirectory, (ref System.IO.Enumeration.FileSystemEntry entry) => entry.ToFullPath(),
            new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint
            })
        {
            ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry entry) => !entry.FileName.StartsWith(".") &&
                !entry.FileName.Equals("node_modules", StringComparison.OrdinalIgnoreCase),
            ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry entry) => !entry.IsDirectory &&
                !entry.FileName.StartsWith(".") && Path.GetExtension(entry.FileName).Equals(".json", StringComparison.OrdinalIgnoreCase)
        };
    }

    private static string LocalFile(string name) => Path.Combine(AppPaths.UserDirectory, name);

    public sealed record DraftRequest(string? Path, WorkflowDocument Document);
    public sealed record UnsavedDraft(Guid Id, string? Path, WorkflowDocument Document, DateTimeOffset SavedAt);
    public sealed record TrustRequest(bool Trusted);
    public sealed record StartupRequest(string Choice);
    public sealed record LayoutRequest(int PaletteWidth = 238, int InspectorWidth = 360, bool ShowLogs = false);

    private static string[] AvailableVariables(IEnumerable<string> names)
    {
        var local = SystemVariables.Read();
        return names.Where(name => !string.IsNullOrEmpty(local.GetValueOrDefault(name) ?? Environment.GetEnvironmentVariable(name))).ToArray();
    }

    private static Task Error(HttpContext context, int status, string message) { context.Response.StatusCode = status; return context.Response.WriteAsJsonAsync(new { message }); }
    public sealed record HistoryPreferencesRequest(bool KeepRecordPreviews);
    public sealed record StartRun(long Revision, string? NodeId);
    public sealed record WsdlDownloadRequest(string? Url);
    public sealed record AppearanceRequest(string? Theme, int? Scale);
    public sealed record ViewPreferencesRequest(bool? SnapToNode, bool? SnapToGrid, bool? ConnectorSettingsModal = null);
    public sealed record SchemaSampleRequest(string Name);
    public sealed record FileMoveRequest(string Name, string NewName);
    public sealed record RequirementsRequest(string Content);
    public sealed record ProjectPathRequest(string Path);
    public sealed record ProjectSaveRequest(string Path, WorkflowDocument Document, bool SeparateCopy = false);
    public sealed record EnvironmentSetupRequest(string? SourceInterpreter);
    public sealed record VariableRequest(string Value);
    public sealed record PackageRequest(string Package);
    public sealed record TerminalRequest(string Command);
    public sealed record RowEditRequest(string Name, int Index, string ModifiedTicks, JsonObject? Row);
    private static ConnectorRunPreview GetCachedRun(RunCoordinator runs, string id, DateTimeOffset capturedAt)
    {
        var cached = runs.GetConnectorPreview(id);
        if (cached?.CapturedAt != capturedAt)
            throw new InvalidOperationException("The selected run is no longer cached. Reopen connector settings to get the latest run.");
        return cached;
    }

    public sealed record RetrySettingsRequest(long Revision, ComponentInstance Component, List<WorkflowNodeAction> Actions, bool Resume);
    public sealed record ConnectorSampleRequest(ComponentInstance Component, string? FileName, string? FileJson, JsonObject? Input, string? SourceId, DateTimeOffset? LatestRunAt = null);
    public sealed record ConnectorPreviewRequest(ComponentInstance Component, int Through, bool Describe, DateTimeOffset? LatestRunAt = null);

    private static void RequirePipelineConnector(string id, ComponentInstance component)
    {
        if (component.Id != id || !ConnectorPipeline.Supports(component.Type))
            throw new InvalidOperationException("Choose a connector that configures outgoing data.");
    }

    private static string InferSchema(string name)
    {
        var path = JsonFiddlerConnector.ResolveDataFile(name);
        if (!File.Exists(path)) throw new FileNotFoundException("Sample file was not found.");
        if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new InvalidOperationException("Schema samples are limited to 8 MB.");
        var payload = JsonStore.ValidateTable(JsonStore.ReadJsonFile(path));
        return InputSchemaValidator.InferFromTable(payload);
    }
}
