using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SimBridge.Application;

public sealed class WorkflowRepository
{
    private readonly object gate = new();
    private readonly string workspace;
    private readonly string preferencesPath;
    private readonly string applicationDirectory;
    private Guid? projectId;
    private string? requirements;
    private readonly string draftPath;
    private readonly string trustDirectory;
    private string? projectPath;
    private string? projectFingerprint;
    private bool isJsonWorkflow;

    private void CopyExampleInput(WorkflowDocument workflow, string target)
    {
        var component = workflow.Components.FirstOrDefault(item => item.Id == "example-read" && item.Type == "read_data");
        var relative = component?.Settings["input_path"]?.ToString();
        if (relative is null || !System.Text.RegularExpressions.Regex.IsMatch(relative,
            @"^examples/orders-[a-f0-9]{8}/input\.json$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)) return;
        var source = AppPaths.Resolve(relative, workspace);
        var destination = AppPaths.Resolve(relative, target);
        if (!Path.GetFullPath(destination).StartsWith(Path.Combine(target, "examples") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        if (!File.Exists(source) || File.Exists(destination)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(source, destination);
    }
    private readonly WorkflowGraphService compiler = new();
    private WorkflowDocument document;

    public WorkflowRepository() : this(AppPaths.WorkspaceDirectory, AppPaths.UserDirectory) { }

    public WorkflowRepository(string workspace) : this(workspace, workspace) { }

    public WorkflowRepository(string workspace, string applicationDirectory) : this(workspace, applicationDirectory, restore: true) { }

    private WorkflowRepository(string workspace, string applicationDirectory, bool restore)
    {
        this.workspace = Path.GetFullPath(workspace);
        Directory.CreateDirectory(this.workspace);
        this.applicationDirectory = Path.GetFullPath(applicationDirectory);
        Directory.CreateDirectory(this.applicationDirectory);
        preferencesPath = Path.Combine(this.applicationDirectory, ".simbridge-project-preferences.json");
        draftPath = Path.Combine(this.applicationDirectory, ".simbridge-draft.json");
        trustDirectory = Path.Combine(this.applicationDirectory, "trusted-workflows");
        document = restore ? Restore() : new WorkflowDocument();
        trustState = projectPath is null ? "trusted" : "pending";
    }

    public string StartupChoice
    {
        get { lock (gate) return ReadPreferences().StartupChoice; }
        set
        {
            if (value is not ("reopen" or "blank" or "ask")) throw new InvalidDataException("Choose a workspace startup behavior.");
            lock (gate) WritePreferences(ReadPreferences() with { StartupChoice = value });
        }
    }

    public string[] RecentProjects
    {
        get { lock (gate) return ReadPreferences().RecentProjects; }
    }

    public static WorkflowRepository OpenForRecovery(string workspace, string? applicationDirectory = null) =>
        new(workspace, applicationDirectory ?? workspace, restore: false);

    private WorkflowDocument Restore()
    {
        var source = preferencesPath;
        try
        {
            var preferences = ReadPreferences();
            if (preferences.StartupChoice == "blank") return new WorkflowDocument();
            projectPath = preferences.LastProjectPath;
            if (projectPath is not null)
            {
                source = projectPath;
                var content = File.ReadAllText(projectPath);
                var project = IncoProject.Parse(content, out isJsonWorkflow);
                projectFingerprint = Fingerprint(content);
                SetManifest(project);
                return project.Workflow;
            }

            if (File.Exists(draftPath))
            {
                source = draftPath;
                var draft = IncoProject.Parse(File.ReadAllText(draftPath));
                requirements = draft.Requirements;
                return draft.Workflow;
            }

            return new WorkflowDocument();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            throw new ProjectRestoreException(source, ex);
        }
    }

    public void RecoverBlank()
    {
        lock (gate)
        {
            if (File.Exists(draftPath))
            {
                var backup = Path.Combine(applicationDirectory, $".simbridge-draft.recovered-{Guid.NewGuid():N}.json");
                File.Move(draftPath, backup);
            }
            SaveLastProjectPath(null);
            document = new WorkflowDocument();
            projectPath = null;
            projectFingerprint = null;
            trustState = "trusted";
            SetManifest(null);
            isJsonWorkflow = false;
        }
    }

    private string trustState;

    public string ProjectFolder
    {
        get
        {
            lock (gate)
                return projectPath is not null ? Path.GetDirectoryName(projectPath)! : workspace;
        }
    }

    public Guid? ProjectId { get { lock (gate) return projectId; } }
    private void SetManifest(IncoProject? project)
    {
        projectId = project?.ProjectId;
        requirements = project?.Requirements;
    }

    private IncoProject Manifest(WorkflowDocument workflow, Guid id) =>
        new()
        {
            ProjectId = id,
            Workflow = workflow.Copy(),
            Requirements = requirements ?? "",
            RequiredSystemVariables = IncoProject.FindSystemVariables(workflow)
        };

    public string GetRequirements()
    {
        lock (gate) return requirements ?? "";
    }

    public void SaveRequirements(string content)
    {
        if (content.Length > 100_000) throw new InvalidDataException("Requirements file is limited to 100 KB.");
        lock (gate)
        {
            content = content.Replace("\r\n", "\n");
            if (projectPath is not null && !isJsonWorkflow)
            {
                var manifest = ReadCurrentManifest();
                manifest.Requirements = content;
                WriteActiveProject(projectPath, manifest);
                SetManifest(manifest);
            }
            else
            {
                Write(document, content);
                requirements = content;
            }
        }
    }
    public string TrustState
    {
        get
        {
            lock (gate)
            {
                if (trustState == "pending" && HasSavedTrust()) trustState = "trusted";
                return trustState;
            }
        }
    }

    private static string Fingerprint(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private string TrustPath(string path) => Path.Combine(trustDirectory, Fingerprint(path) + ".sha256");

    private bool HasSavedTrust()
    {
        if (projectPath is null || projectFingerprint is null) return false;
        try { return File.ReadAllText(TrustPath(projectPath)) == projectFingerprint; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private void SaveTrust(string path, string fingerprint)
    {
        Directory.CreateDirectory(trustDirectory);
        WriteAtomically(TrustPath(path), fingerprint, overwrite: true);
    }

    private IncoProject ReadCurrentManifest()
    {
        var content = File.ReadAllText(projectPath!);
        if (Fingerprint(content) != projectFingerprint) throw new RevisionConflictException();
        var manifest = IncoProject.Parse(content, out var jsonWorkflow);
        if (jsonWorkflow || manifest.Workflow.Revision != document.Revision) throw new RevisionConflictException();
        manifest.ProjectId ??= projectId ?? Guid.NewGuid();
        return manifest;
    }

    public void SetTrust(bool trusted)
    {
        lock (gate)
        {
            if (trusted && projectPath is not null && projectFingerprint is not null)
                SaveTrust(projectPath, projectFingerprint);
            trustState = trusted ? "trusted" : "review";
        }
    }

    public WorkflowDocument Get() { lock (gate) return document.Copy(); }

    public string? ProjectPath { get { lock (gate) return projectPath; } }
    public bool IsJsonWorkflow { get { lock (gate) return isJsonWorkflow; } }
    public List<string> RequiredSystemVariables { get { lock (gate) return IncoProject.FindSystemVariables(document); } }

    public void New()
    {
        lock (gate)
        {
            File.Delete(draftPath);
            SaveLastProjectPath(null);
            document = new WorkflowDocument();
            projectPath = null;
            projectFingerprint = null;
            trustState = "trusted";
            SetManifest(null);
            requirements = "";
            isJsonWorkflow = false;
        }
    }

    public IncoProject Open(string path, Action<IncoProject>? prepare = null)
    {
        lock (gate)
        {
            var fullPath = Path.GetFullPath(path);
            var content = File.ReadAllText(fullPath);
            var project = IncoProject.Parse(content, out var jsonWorkflow);
            prepare?.Invoke(project);
            SaveLastProjectPath(fullPath, project.ProjectId);
            document = project.Workflow.Copy();
            projectPath = fullPath;
            projectFingerprint = Fingerprint(content);
            trustState = "pending";
            SetManifest(project);
            isJsonWorkflow = jsonWorkflow;
            return project;
        }
    }

    public SaveResult SaveProject(WorkflowDocument candidate, string path, bool separateCopy = false)
    {
        lock (gate)
        {
            var fullPath = Path.GetFullPath(path);
            if (isJsonWorkflow && !Path.GetExtension(fullPath).Equals(".inco", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Save this JSON workflow as an .inco project.");
            if (isJsonWorkflow && SamePath(fullPath, projectPath))
                throw new InvalidOperationException("Choose a new path for the converted JSON workflow.");
            if (separateCopy && SamePath(fullPath, projectPath))
                throw new InvalidOperationException("Choose a different file for the copy.");
            if (!separateCopy) CheckRevision(candidate);
            var sameFile = SamePath(fullPath, projectPath);
            var folder = Path.GetDirectoryName(fullPath)!;
            using var paths = AppPaths.UseProject(folder);
            var (saved, diagnostics) = PrepareSave(candidate);
            if (projectPath is null) CopyExampleInput(saved, folder);
            var manifest = Manifest(saved, sameFile && !separateCopy ? projectId ?? Guid.NewGuid() : Guid.NewGuid());
            var trusted = !separateCopy && TrustState == "trusted";
            var fingerprint = WriteProject(fullPath, manifest, overwrite: !separateCopy);
            if (!separateCopy)
            {
                SaveLastProjectPath(fullPath, manifest.ProjectId);
                document = saved;
                projectPath = fullPath;
                UpdateSavedTrust(fullPath, fingerprint, trusted);
                SetManifest(manifest);
                isJsonWorkflow = false;
            }
            return new SaveResult(saved.Copy(), diagnostics);
        }
    }

    public SaveResult Save(WorkflowDocument candidate)
    {
        lock (gate)
        {
            CheckRevision(candidate);
            var (saved, diagnostics) = PrepareSave(candidate);
            if (projectPath is null || isJsonWorkflow) Write(saved);
            else
            {
                var manifest = Manifest(saved, projectId ?? Guid.NewGuid());
                WriteActiveProject(projectPath, manifest);
                SetManifest(manifest);
            }
            document = saved;
            return new SaveResult(saved.Copy(), diagnostics);
        }
    }

    private (WorkflowDocument, List<Diagnostic>) PrepareSave(WorkflowDocument candidate)
    {
        if (candidate.Version != 1) throw new InvalidDataException("Unsupported document version.");
        var saved = candidate.Copy();
        ProjectCredentials.StoreLocally(saved, applicationDirectory);
        var diagnostics = Validate(saved);
        saved.Revision++;
        return (saved, diagnostics);
    }

    private void CheckRevision(WorkflowDocument candidate)
    {
        if (candidate.Revision != document.Revision) throw new RevisionConflictException();
    }

    private static bool SamePath(string path, string? other) => string.Equals(path, other,
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    public bool DisableRecurringStartAfterFailure(string nodeId)
    {
        lock (gate)
        {
            var candidate = document.Copy();
            var node = candidate.Graph.Nodes.SingleOrDefault(item => item.Id == nodeId);
            var start = candidate.Components.SingleOrDefault(item => item.Id == node?.ConnectorId && item.Type == "start");
            if (start is null || ConnectorRegistry.GetDefinition("start").ReadSettings(start.Settings) is not
                StartSettings { Recurring: true, DisableRecurringOnError: true }) return false;
            start.Settings["recurring"] = false;
            Save(candidate);
            return true;
        }
    }

    public void CaptureDataCheckerSchemaProposals(long expectedRevision, ConnectorConfigFile config)
    {
        lock (gate)
        {
            if (document.Revision != expectedRevision) return;
            var candidate = document.Copy();
            var changed = false;
            foreach (var instance in config.Connectors)
            {
                if (instance.Settings is not DataCheckerSettings settings || settings.InputSchemaMode != "automatic" || settings.InputSchemaConfirmed ||
                    string.IsNullOrWhiteSpace(settings.InputSchemaJson)) continue;
                var component = candidate.Components.FirstOrDefault(item => item.Id.Equals(instance.Id, StringComparison.OrdinalIgnoreCase));
                if (component is null) continue;
                if (component.Settings["input_schema_json"]?.GetValue<string>() == settings.InputSchemaJson &&
                    component.Settings["input_schema_confirmed"]?.GetValue<bool>() == false) continue;
                component.Settings["input_schema_json"] = settings.InputSchemaJson;
                component.Settings["input_schema_confirmed"] = false;
                changed = true;
            }
            if (changed) _ = Save(candidate);
        }
    }

    public List<Diagnostic> Validate(WorkflowDocument candidate, bool requireStart = true)
    {
        var issues = new List<Diagnostic>();
        if (candidate.Version != 1) issues.Add(new("Unsupported document version."));
        if (candidate.Components.Any(c => string.IsNullOrWhiteSpace(c.Id)) || candidate.Components.Select(c => c.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != candidate.Components.Count)
            issues.Add(new("Component IDs must be unique and nonempty."));
        if (candidate.Graph.Nodes.Any(n => string.IsNullOrWhiteSpace(n.Id)) || candidate.Graph.Nodes.Select(n => n.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != candidate.Graph.Nodes.Count)
            issues.Add(new("Node IDs must be unique and nonempty."));
        if (candidate.Graph.Nodes.Select(n => n.ConnectorId).Distinct().Count() != candidate.Graph.Nodes.Count)
            issues.Add(new("Each connector instance can appear only once in the graph."));
        foreach (var node in candidate.Graph.Nodes)
        {
            var component = candidate.Components.FirstOrDefault(c => c.Id == node.ConnectorId);
            if (component is null) { issues.Add(new("Missing connector instance.", node.Id)); continue; }
            if (!double.IsFinite(node.X) || !double.IsFinite(node.Y)) issues.Add(new("Invalid position.", node.Id));
            try
            {
                var definition = ConnectorRegistry.GetDefinition(component.Type);
                definition.ReadSettings(component.Settings);
                foreach (var action in node.Actions)
                    if (!definition.Actions.Any(a => a.Key == action.Action)) issues.Add(new("Unsupported action: " + action.Action, node.Id));
                if (node.Actions.Select(a => a.Action).Distinct().Count() != node.Actions.Count) issues.Add(new("Duplicate action.", node.Id));
            }
            catch (Exception ex) when (ex is InvalidOperationException or JsonException) { issues.Add(new(ex.Message, node.Id)); }
        }
        foreach (var edge in candidate.Graph.Connections)
            if (!candidate.Graph.Nodes.Any(n => n.Id == edge.SourceNodeId) || !candidate.Graph.Nodes.Any(n => n.Id == edge.TargetNodeId))
                issues.Add(new("A connection references a missing node."));
        if (issues.Count == 0)
            try { compiler.Compile(candidate.Graph, candidate.ToConfig(), candidate.Name, requireStart); }
            catch (InvalidOperationException ex) { issues.Add(new(ex.Message)); }
        return issues;
    }

    private void Write(WorkflowDocument value, string? draftRequirements = null)
    {
        var path = draftPath;
        var draft = IncoProject.FromWorkflow(value, draftRequirements ?? requirements ?? "");
        WriteProject(path, draft);
    }

    private void WriteActiveProject(string path, IncoProject project)
    {
        var trusted = TrustState == "trusted";
        UpdateSavedTrust(path, WriteProject(path, project), trusted);
    }

    private void UpdateSavedTrust(string path, string fingerprint, bool trusted)
    {
        projectFingerprint = fingerprint;
        if (!trusted) return;
        try { SaveTrust(path, fingerprint); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not update saved workflow trust: {0}", ex.Message);
        }
    }

    private static string WriteProject(string path, IncoProject project, bool overwrite = true)
    {
        var content = JsonSerializer.Serialize(project, AppPaths.JsonOptions);
        WriteAtomically(path, content, overwrite);
        return Fingerprint(content);
    }

    private static void WriteAtomically(string path, string content, bool overwrite)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content);
            File.Move(temporary, path, overwrite);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private sealed record ProjectPreferences(string? LastProjectPath, string[] RecentProjects, string StartupChoice, Dictionary<Guid, string>? KnownProjects = null);

    private ProjectPreferences ReadPreferences()
    {
        if (!File.Exists(preferencesPath)) return new(null, [], "reopen");
        using var json = JsonDocument.Parse(File.ReadAllText(preferencesPath));
        if (json.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The workspace project preference is invalid.");
        var root = json.RootElement;
        string? path = root.TryGetProperty("lastProjectPath", out var value) ? value.GetString() : null;
        if (path is not null && !Path.IsPathFullyQualified(path))
            throw new InvalidDataException("The saved project path must be absolute.");
        var recent = root.TryGetProperty("recentProjects", out var entries) && entries.ValueKind == JsonValueKind.Array
            ? entries.EnumerateArray().Where(entry => entry.ValueKind == JsonValueKind.String)
                .Select(entry => entry.GetString()!).Where(Path.IsPathFullyQualified).Take(10).ToArray()
            : path is null ? [] : new[] { path };
        var choice = root.TryGetProperty("startupChoice", out var stored) && stored.ValueKind == JsonValueKind.String
            ? stored.GetString() : "reopen";
        var known = root.TryGetProperty("knownProjects", out var knownProjects)
            ? knownProjects.Deserialize<Dictionary<Guid, string>>() : null;
        return new(path, recent, choice is "blank" or "ask" ? choice : "reopen", known);
    }

    private ProjectPreferences ReadRecoverablePreferences()
    {
        try { return ReadPreferences(); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException)
        { return new(null, [], "reopen"); }
    }

    private void SaveLastProjectPath(string? path, Guid? id = null)
    {
        var preferences = ReadRecoverablePreferences();
        var known = preferences.KnownProjects ?? new Dictionary<Guid, string>();
        string? movedFrom = null;
        if (path is not null && id is { } project)
        {
            known.TryGetValue(project, out movedFrom);
            known[project] = path;
        }
        var recent = path is null ? preferences.RecentProjects
            : new[] { path }.Concat(preferences.RecentProjects.Where(previous =>
                !SamePath(path, previous) && !SamePath(previous, movedFrom))).Take(10).ToArray();
        WritePreferences(preferences with { LastProjectPath = path, RecentProjects = recent, KnownProjects = known });
    }

    private void WritePreferences(ProjectPreferences preferences)
    {
        var temporary = preferencesPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new { lastProjectPath = preferences.LastProjectPath, recentProjects = preferences.RecentProjects, startupChoice = preferences.StartupChoice, knownProjects = preferences.KnownProjects }));
            File.Move(temporary, preferencesPath, true);
        }
        finally { File.Delete(temporary); }
    }
}


public sealed class ProjectRestoreException(string path, Exception cause)
    : Exception($"Could not restore the project from {path}. {cause.Message}", cause)
{
    public string SourcePath { get; } = path;
}
