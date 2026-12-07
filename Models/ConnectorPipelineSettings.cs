namespace IncoConnector;

public sealed class ConnectorPipelineSettings
{
    public int SavedThrough { get; set; }
    public ConnectorStructureSettings Structure { get; set; } = new();
    public Dictionary<string, string> Types { get; set; } = new(StringComparer.Ordinal);
    public List<ConnectorSemanticRule> Semantics { get; set; } = [];
    public ConnectorValidationSettings Validation { get; set; } = new();
    public bool HasSavedSchema() => SavedThrough == 4 && !string.IsNullOrWhiteSpace(Validation.Schema);
}

public sealed class ConnectorStructureSettings
{
    public string Model { get; set; } = "table";
    public string Path { get; set; } = "";
    public bool KeepRaw { get; set; }
    public bool FillMissing { get; set; }
    public bool DropAllNull { get; set; }
    public List<string> DropColumns { get; set; } = [];
    public string Language { get; set; } = "";
    public string Script { get; set; } = "";
}

public sealed class ConnectorSemanticRule
{
    public string Column { get; set; } = "";
    public string Output { get; set; } = "";
    public bool KeepSource { get; set; }
    public string Language { get; set; } = "";
    public string Script { get; set; } = "";
    public string Type { get; set; } = "";
}

public sealed class ConnectorValidationSettings
{
    public bool BlockWorkflow { get; set; } = true;
    public int? MinimumRows { get; set; }
    public List<ConnectorSchemaColumn> Columns { get; set; } = [];
    public string? Schema { get; set; }
    public string? AdvancedSchema { get; set; }
}

public sealed record ConnectorSchemaColumn(string Name, string Type, bool Nullable);
