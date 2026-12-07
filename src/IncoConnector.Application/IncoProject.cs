using System.Text.Json;
using System.Text.RegularExpressions;

namespace IncoConnector.Application;

public sealed class IncoProject
{
    public int FormatVersion { get; set; } = 1;
    public Guid? ProjectId { get; set; }
    public WorkflowDocument Workflow { get; set; } = new();
    public string Requirements { get; set; } = "";
    public List<string> RequiredSystemVariables { get; set; } = [];

    public static IncoProject FromWorkflow(WorkflowDocument workflow, string requirements) => new()
    {
        Workflow = workflow.Copy(),
        Requirements = requirements,
        RequiredSystemVariables = FindSystemVariables(workflow)
    };

    public static IncoProject Parse(string content) => Parse(content, out _);

    internal static IncoProject Parse(string content, out bool isJsonWorkflow)
    {
        using var json = JsonDocument.Parse(content);
        var root = json.RootElement;
        var formatVersion = Property(root, "formatVersion");
        var nestedWorkflow = Property(root, "workflow");
        isJsonWorkflow = formatVersion.ValueKind == JsonValueKind.Undefined && nestedWorkflow.ValueKind == JsonValueKind.Undefined;

        if (!isJsonWorkflow)
            CheckVersion(formatVersion, "project format");

        var workflow = isJsonWorkflow ? root : nestedWorkflow;
        var graph = Property(workflow, "graph");
        if (Property(workflow, "components").ValueKind != JsonValueKind.Array ||
            Property(graph, "nodes").ValueKind != JsonValueKind.Array ||
            Property(graph, "connections").ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("A workflow requires components, nodes and connections.");
        CheckVersion(Property(workflow, "version"), "workflow");

        var project = isJsonWorkflow
            ? new IncoProject { Workflow = workflow.Deserialize<WorkflowDocument>(AppPaths.SerializerOptions)! }
            : root.Deserialize<IncoProject>(AppPaths.SerializerOptions)!;
        if (project.Requirements is null || project.Requirements.Length > 100_000)
            throw new InvalidDataException("Requirements must be text no longer than 100,000 characters.");
        if (project.Workflow.Components.Any(component => component?.Settings is null || component.Type is null) ||
            project.Workflow.Graph.Nodes.Any(node => node?.Actions is null || node.Actions.Any(action => action is null)) ||
            project.Workflow.Graph.Connections.Any(connection => connection is null))
            throw new InvalidDataException("The workflow contains an invalid component, node, action, or connection.");
        var inferred = FindSystemVariables(project.Workflow);
        project.Workflow.DeclaredSystemVariables = (project.Workflow.DeclaredSystemVariables ?? [])
            .Concat((project.RequiredSystemVariables ?? []).Except(inferred, StringComparer.Ordinal))
            .Where(IsVariableName).Distinct(StringComparer.Ordinal).ToList();
        project.RequiredSystemVariables = FindSystemVariables(project.Workflow);
        return project;
    }

    private static JsonElement Property(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Object) return default;
        var match = default(JsonElement);
        foreach (var property in value.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (match.ValueKind != JsonValueKind.Undefined)
                throw new InvalidDataException($"The document contains duplicate {name} fields.");
            match = property.Value;
        }
        return match;
    }

    private static void CheckVersion(JsonElement value, string format)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var version))
            throw new InvalidDataException($"A valid {format} version is required.");
        if (version != 1) throw new InvalidDataException($"Unsupported {format} version {version}.");
    }

    public static List<string> FindSystemVariables(WorkflowDocument workflow)
    {
        var variables = new HashSet<string>((workflow.DeclaredSystemVariables ?? []).Where(IsVariableName), StringComparer.Ordinal);
        foreach (var component in workflow.Components)
        {
            if (component.Type == "api" && component.Settings["secret_environment_variable"]?.GetValue<string>() is { } apiName)
                Add(apiName);
            if (component.Type == "sql")
                foreach (var profile in ProjectCredentials.SqlProfiles(component))
                    foreach (var (key, value) in profile)
                        if (key.Equals("PasswordEnvironmentVariable", StringComparison.OrdinalIgnoreCase) && value is System.Text.Json.Nodes.JsonValue reference &&
                            reference.TryGetValue<string>(out var sqlName)) Add(sqlName);
            if (component.Type == "python")
            {
                var script = component.Settings["script"]?.GetValue<string>() ?? "";
                foreach (Match match in Regex.Matches(script, """(?<![\w.])os\s*\.\s*environ\s*\[\s*(['"])([A-Za-z_][A-Za-z0-9_]*)\1\s*\]"""))
                    Add(match.Groups[2].Value);
                foreach (Match match in Regex.Matches(script, """(?<![\w.])os\s*\.\s*(?:environ\s*\.\s*get|getenv)\s*\(\s*(['"])([A-Za-z_][A-Za-z0-9_]*)\1\s*(?=[,)])"""))
                    Add(match.Groups[2].Value);
                var declared = component.Settings["required_system_variables"]?.GetValue<string>() ?? "";
                foreach (var name in Regex.Split(declared, @"[,\s]+")) Add(name);
            }
            if (component.Type == "typescript")
                foreach (Match match in Regex.Matches(component.Settings["script"]?.GetValue<string>() ?? "", "process\\.env(?:\\[['\"]([A-Za-z_][A-Za-z0-9_]*)['\"]\\]|\\.([A-Za-z_][A-Za-z0-9_]*))"))
                    Add(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value);
        }
        return variables.Order(StringComparer.Ordinal).ToList();

        void Add(string name)
        {
            if (IsVariableName(name)) variables.Add(name);
        }
    }

    private static bool IsVariableName(string? name) =>
        name is not null && Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]*\z");
}
