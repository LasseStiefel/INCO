using System.Text.Json;
using SimBridge;
using SimBridge.Application;

internal static class ProjectRepositoryChecks
{
    internal static void Run(string scratch)
    {
        CheckPersistedTrust(Path.Combine(scratch, "workflow-trust"));

        var firstWorkspace = Path.Combine(scratch, "first");
        var secondWorkspace = Path.Combine(scratch, "second");
        var first = new WorkflowRepository(firstWorkspace);
        var second = new WorkflowRepository(secondWorkspace);
        var jsonWorkflow = new WorkflowDocument
        {
            Name = "JSON workflow example",
            Components = [
                new() { Id = "start", Type = "start" },
                new() { Id = "save", Type = "save_json" }
            ],
            Graph = new()
            {
                Nodes = [new() { Id = "source", ConnectorId = "start" }, new() { Id = "output", ConnectorId = "save" }],
                Connections = [new() { SourceNodeId = "source", TargetNodeId = "output" }]
            }
        };
        var jsonWorkflowPath = Path.Combine(firstWorkspace, "workflow.json");
        var jsonWorkflowContent = JsonSerializer.Serialize(jsonWorkflow, AppPaths.JsonOptions);
        File.WriteAllText(jsonWorkflowPath, jsonWorkflowContent);
        first.Open(jsonWorkflowPath);
        Check(first.IsJsonWorkflow && first.Get().Components.Count == 2 && first.Get().Graph.Nodes.Count == 2 &&
            first.Get().Graph.Connections.Single().TargetNodeId == "output", "Opening workflow JSON preserves the populated workflow");
        first.Save(first.Get());
        Check(File.ReadAllText(jsonWorkflowPath) == jsonWorkflowContent, "Draft saves preserve the JSON workflow source");

        var rejected = Path.Combine(secondWorkspace, "unknown.inco");
        File.WriteAllText(rejected, JsonSerializer.Serialize(new IncoProject { FormatVersion = 2, Workflow = jsonWorkflow }));
        try
        {
            first.Open(rejected);
            throw new Exception("Unsupported project was opened");
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("Unsupported project format version 2")) { }
        Check(first.ProjectPath == jsonWorkflowPath && first.Get().Graph.Nodes.Count == 2 &&
            new WorkflowRepository(firstWorkspace).ProjectPath == jsonWorkflowPath, "An unsupported project leaves the active document and preference intact");
        Check(new WorkflowRepository(secondWorkspace).ProjectPath is null, "A new workspace does not restore another workspace's project");

        var secondProject = Path.Combine(secondWorkspace, "second.inco");
        var old = second.Get();
        second.SaveRequirements("pandas==2.2.3\n");
        second.SaveProject(old, secondProject);
        var original = File.ReadAllText(secondProject);
        old.Name = "Stale edit";
        try
        {
            second.SaveProject(old, secondProject);
            throw new Exception("Stale save replaced the active project");
        }
        catch (RevisionConflictException) { }
        Check(File.ReadAllText(secondProject) == original && second.Get().Name != old.Name,
            "An explicit stale save preserves the current project");
        var copyPath = Path.Combine(firstWorkspace, "recovery.inco");
        second.SaveProject(old, copyPath, separateCopy: true);
        Check(ReadProject(copyPath).Workflow.Name == old.Name && second.ProjectPath == secondProject,
            "A separate copy keeps stale edits without changing the active project");
        Check(ReadProject(secondProject).Requirements == "pandas==2.2.3\n",
            "A second workspace receives the requirements last written to the saving workspace");
        const string dataPath = "input.json";
        File.WriteAllText(AppPaths.Resolve(dataPath, firstWorkspace), "first");
        File.WriteAllText(AppPaths.Resolve(dataPath, secondWorkspace), "second");
        Check(new WorkflowRepository(firstWorkspace).ProjectPath == jsonWorkflowPath &&
            new WorkflowRepository(secondWorkspace).ProjectPath == secondProject &&
            File.ReadAllText(AppPaths.Resolve(dataPath, firstWorkspace)) == "first" &&
            File.ReadAllText(AppPaths.Resolve(dataPath, secondWorkspace)) == "second",
            "Each workspace restores its own project and resolves the same relative path locally");
        var credentialProject = second.Get();
        credentialProject.Components = [
            new() { Type = "sql", Settings = System.Text.Json.Nodes.JsonNode.Parse("""{"profiles":[{"Password":"test-sql-value"}]}""")!.AsObject() },
            new() { Type = "api", Settings = System.Text.Json.Nodes.JsonNode.Parse("""{"secret_value":"test-api-value"}""")!.AsObject() }
        ];
        second.SaveProject(credentialProject, secondProject);
        var shared = File.ReadAllText(secondProject);
        var local = File.ReadAllText(Path.Combine(secondWorkspace, ".env"));
        var received = ReadProject(secondProject);
        Check(!shared.Contains("test-sql-value") && !shared.Contains("test-api-value") &&
            local.Contains("test-sql-value") && local.Contains("test-api-value") &&
            received.RequiredSystemVariables.Count == 2 && !File.Exists(Path.Combine(firstWorkspace, ".env")),
            "The project contains credential references and only the saving workspace holds their values");

        var python = new WorkflowDocument
        {
            Components = [new() { Type = "python", Settings = new System.Text.Json.Nodes.JsonObject
            {
                ["script"] = """os.environ["INDEX"]; os.environ.get('GET', 'default'); os.getenv("GETENV"); os.environ[name]""",
                ["required_system_variables"] = "DYNAMIC, OTHER DYNAMIC"
            } }]
        };
        var manifest = IncoProject.FromWorkflow(python, "");
        manifest.RequiredSystemVariables.Add("DECLARED_IN_PROJECT");
        var reopened = IncoProject.Parse(JsonSerializer.Serialize(manifest));
        Check(IncoProject.FromWorkflow(reopened.Workflow, "").RequiredSystemVariables.SequenceEqual(
            new[] { "DECLARED_IN_PROJECT", "DYNAMIC", "GET", "GETENV", "INDEX", "OTHER" }),
            "The requirements manifest includes common Python lookups and retains explicit declarations");

        var recoveryWorkspace = Path.Combine(scratch, "startup-recovery");
        Directory.CreateDirectory(recoveryWorkspace);
        var preferences = Path.Combine(recoveryWorkspace, ".simbridge-project-preferences.json");
        var draft = Path.Combine(recoveryWorkspace, ".simbridge-draft.json");
        var rejectedContents = File.ReadAllText(rejected);
        File.WriteAllText(preferences, JsonSerializer.Serialize(new { lastProjectPath = rejected }));
        CheckRestoreError(rejected, error => error.InnerException is InvalidDataException &&
            error.Message.Contains("Unsupported project format version 2"));
        var recovery = WorkflowRepository.OpenForRecovery(recoveryWorkspace);
        recovery.Open(jsonWorkflowPath);
        Check(new WorkflowRepository(recoveryWorkspace).Get().Graph.Nodes.Count == 2 &&
            File.ReadAllText(rejected) == rejectedContents, "Startup recovery can open another project and preserves the rejected file");

        const string unreadableDraft = "{ invalid JSON";
        File.WriteAllText(preferences, """{"lastProjectPath": null}""");
        File.WriteAllText(draft, unreadableDraft);
        CheckRestoreError(draft, error => error.InnerException is JsonException);
        recovery = WorkflowRepository.OpenForRecovery(recoveryWorkspace);
        recovery.RecoverBlank();
        var freshRecovery = new WorkflowRepository(recoveryWorkspace);
        Check(freshRecovery.ProjectPath is null && freshRecovery.Get().Graph.Nodes.Count == 0 &&
            Directory.GetFiles(recoveryWorkspace, ".simbridge-draft.recovered-*.json")
                .Any(path => File.ReadAllText(path) == unreadableDraft) &&
            File.ReadAllText(rejected) == rejectedContents,
            "Blank startup recovery survives restart and preserves the unreadable draft and original project");

        void CheckRestoreError(string source, Func<ProjectRestoreException, bool> condition)
        {
            try
            {
                _ = new WorkflowRepository(recoveryWorkspace);
                throw new Exception("Startup restoration did not report the invalid project");
            }
            catch (ProjectRestoreException ex) when (ex.SourcePath == source && condition(ex)) { }
        }

        var application = Path.Combine(scratch, "application-store");
        var jsonRepository = new WorkflowRepository(secondWorkspace, application);
        jsonRepository.Open(jsonWorkflowPath);
        var restoredFromAnotherLaunch = new WorkflowRepository(secondWorkspace, application);
        Check(restoredFromAnotherLaunch.ProjectPath == jsonWorkflowPath &&
            restoredFromAnotherLaunch.IsJsonWorkflow &&
            restoredFromAnotherLaunch.ProjectFolder == Path.GetDirectoryName(jsonWorkflowPath),
            "An explicitly opened JSON workflow restores and resolves files from its own folder");
        var convertedPath = Path.Combine(scratch, "converted", "project.inco");
        jsonRepository.SaveProject(jsonRepository.Get(), convertedPath);
        var reopenedProject = new WorkflowRepository(secondWorkspace, application);
        Check(reopenedProject.ProjectPath == convertedPath && !reopenedProject.IsJsonWorkflow &&
            reopenedProject.ProjectFolder == Path.GetDirectoryName(convertedPath) &&
            reopenedProject.Get().Graph.Connections.Single().TargetNodeId == "output" &&
            File.ReadAllText(jsonWorkflowPath) == jsonWorkflowContent,
            "Saving a JSON workflow as an Inco project uses the new folder and preserves the source");

        var defaultWorkspace = Path.Combine(scratch, "default-json-workspace");
        var defaultWorkflowPath = Path.Combine(defaultWorkspace, "workflow_document.json");
        Directory.CreateDirectory(defaultWorkspace);
        File.WriteAllText(defaultWorkflowPath, jsonWorkflowContent);
        var defaultJsonProject = new WorkflowRepository(defaultWorkspace);
        Check(defaultJsonProject.ProjectPath is null && defaultJsonProject.Get().Graph.Nodes.Count == 0,
            "Initial startup ignores old workspace workflow JSON");

        first.New();
        Check(new WorkflowRepository(firstWorkspace).ProjectPath is null &&
            new WorkflowRepository(firstWorkspace).Get().Graph.Nodes.Count == 0,
            "A new blank project stays blank after restarting");
    }

    private static void CheckPersistedTrust(string folder)
    {
        var application = Path.Combine(folder, "application");
        var firstWorkspace = Path.Combine(folder, "first");
        var secondWorkspace = Path.Combine(folder, "second");
        var path = Path.Combine(folder, "project.inco");
        var copyPath = Path.Combine(folder, "copy.inco");
        var first = new WorkflowRepository(firstWorkspace, application);
        first.SaveProject(first.Get(), path);
        var second = new WorkflowRepository(secondWorkspace, application);
        Check(second.TrustState == "trusted", "Another launch restores trust for a newly created workflow");

        var original = File.ReadAllText(path);
        File.Copy(path, copyPath);
        second.Open(copyPath);
        Check(second.TrustState == "pending", "A different path requires its own trust decision");
        second.SetTrust(false);
        Check(new WorkflowRepository(secondWorkspace, application).TrustState == "pending",
            "Choosing Review does not grant trust on the next launch");
        second.SetTrust(true);
        Check(new WorkflowRepository(firstWorkspace, application).TrustState == "trusted",
            "An explicit trust decision survives restarting with the same application data");

        first.Open(path);
        first.Save(first.Get());
        first.SaveRequirements("pandas==2.2.3\n");
        second.Open(path);
        Check(second.TrustState == "trusted", "Saving a trusted project and its requirements keeps it trusted");
        File.WriteAllText(path, original);
        first.Open(path);
        Check(first.TrustState == "pending", "An externally replaced workflow requires review even with the same project ID");
        File.AppendAllText(path, "\n");
        first.SetTrust(true);
        second.Open(path);
        Check(second.TrustState == "pending", "Trust applies to the opened contents even if the file changed before approval");
        second.Open(copyPath);
        Check(second.TrustState == "trusted", "Approving one workflow preserves the record for another workflow");
    }

    private static IncoProject ReadProject(string path) => IncoProject.Parse(File.ReadAllText(path));

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("FAILED: " + message);
        Console.WriteLine("PASS: " + message);
    }
}
