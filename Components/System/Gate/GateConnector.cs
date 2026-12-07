using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace IncoConnector;

public sealed class GateSettings : ConnectorSettings
{
    [JsonPropertyName("combine")] public string Combine { get; set; } = "all";
    [JsonPropertyName("conditions")] public List<GateCondition> Conditions { get; set; } = new() { new() };
}

public sealed class GateCondition
{
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [JsonPropertyName("mode")] public string Mode { get; set; } = "cell";
    [JsonPropertyName("left_path")] public string LeftPath { get; set; } = "";
    [JsonPropertyName("left_column")] public string LeftColumn { get; set; } = "";
    [JsonPropertyName("left_row")] public int LeftRow { get; set; } = 1;
    [JsonPropertyName("operator")] public string Operator { get; set; } = "equals";
    [JsonPropertyName("right_source")] public string RightSource { get; set; } = "literal";
    [JsonPropertyName("right_path")] public string RightPath { get; set; } = "";
    [JsonPropertyName("right_column")] public string RightColumn { get; set; } = "";
    [JsonPropertyName("right_row")] public int RightRow { get; set; } = 1;
    [JsonPropertyName("value")] public string Value { get; set; } = "";
    [JsonPropertyName("value_type")] public string ValueType { get; set; } = "text";
    [JsonPropertyName("match")] public string Match { get; set; } = "all";
    [JsonPropertyName("case_sensitive")] public bool CaseSensitive { get; set; } = true;
    [JsonPropertyName("ignore_row_order")] public bool IgnoreRowOrder { get; set; }
}

public sealed record GateConditionResult(int Number, bool Passed, string Message);
public sealed record GateEvaluation(bool Open, IReadOnlyList<GateConditionResult> Conditions)
{
    public string Message => $"Gate {(Open ? "open" : "closed")}. " + string.Join(" ", Conditions.Select(c => $"Condition {c.Number}: {c.Message}"));
}

public sealed class GateConnector(ConnectorInstance config) : ConnectorBase<GateSettings>(config)
{
    public override string TypeName => Config.ConnectorType;
    public override JsonObject FetchJson() => throw new InvalidOperationException("Gate checks data without producing an output file.");
    public Task<GateEvaluation> EvaluateAsync(CancellationToken token) => Task.Run(() => Evaluate(token), token);
    public override async Task<ComponentExecutionResult> ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
    {
        if (step.Action is not ("gate_check" or "branch_check")) return await base.ExecuteAsync(step, nodeId, input, token);
        var result = await Task.Run(() => Evaluate(token, input), token);
        if (step.Action == "branch_check")
            return new(input.Copy(), $"Selected the {result.Open.ToString().ToLowerInvariant()} output.") { BranchResult = result.Open };
        return new(input.Copy(), result.Message, result.Open);
    }

    public static void ValidateSettings(GateSettings settings, bool branch = false)
    {
        if (settings.Combine is not ("all" or "any")) throw new InvalidOperationException("Gate: choose all or any conditions.");
        if (settings.Conditions is null || settings.Conditions.Count is < 1 or > 100)
            throw new InvalidOperationException("Gate requires between 1 and 100 conditions.");
        for (var i = 0; i < settings.Conditions.Count; i++)
        {
            var c = settings.Conditions[i];
            void Invalid(string message) => throw new InvalidOperationException($"Gate condition {i + 1}: {message}");
            if (c is null) { Invalid("condition is missing."); continue; }
            if (branch && c.Mode == "file_exists")
            {
                if (string.IsNullOrWhiteSpace(c.Value)) Invalid("enter a file path.");
                continue;
            }
            if (c.Mode is not ("cell" or "column" or "row" or "table" or "row_count")) Invalid("select a comparison scope.");
            ValidateSource(c.LeftPath);
            if (c.RightSource is not ("literal" or "data")) Invalid("select a comparison source.");
            var unary = c.Operator is "is_empty" or "is_not_empty";
            var structural = c.Mode is "row" or "table";
            if (structural && (c.RightSource != "data" || c.Operator is not ("equals" or "not_equals"))) Invalid("rows and tables compare with another data source using equals or does not equal.");
            if (c.Operator is not ("equals" or "not_equals" or "greater_than" or "greater_or_equal" or "less_than" or "less_or_equal" or "contains" or "not_contains" or "starts_with" or "ends_with" or "is_empty" or "is_not_empty")) Invalid("select a supported operator.");
            if (c.Mode is "cell" or "column" && string.IsNullOrWhiteSpace(c.LeftColumn)) Invalid("select a left column.");
            if (c.Mode is "cell" or "row" && c.LeftRow < 1) Invalid("row numbers begin at 1.");
            if (!unary && c.RightSource == "data")
            {
                ValidateSource(c.RightPath);
                if (c.Mode is "cell" or "column" && string.IsNullOrWhiteSpace(c.RightColumn)) Invalid("select a right column.");
                if (c.Mode is "cell" or "row" && c.RightRow < 1) Invalid("row numbers begin at 1.");
            }
            if (c.Match is not ("all" or "any" or "none")) Invalid("select all, any or no rows.");
            if (c.ValueType is not ("text" or "number" or "boolean" or "null")) Invalid("select a value type.");
            if (!structural && !unary && c.Mode != "row_count" && c.ValueType == "null" && c.RightSource != "literal") Invalid("compare with a fixed null value or use an empty check.");
            if (c.Operator is "greater_than" or "greater_or_equal" or "less_than" or "less_or_equal" && c.ValueType != "number" && c.Mode != "row_count") Invalid("ordered comparisons require the Number type.");
            if (c.Operator is "contains" or "not_contains" or "starts_with" or "ends_with" && (c.ValueType != "text" || c.Mode == "row_count")) Invalid("text comparisons require the Text type.");
            if (c.Mode == "row_count" && unary) Invalid("compare the row count with a number.");
            if (!unary && !structural && c.RightSource == "literal") _ = Literal(c);
        }
    }

    private static void ValidateSource(string path)
    {
        if (!string.IsNullOrWhiteSpace(path) && !path.StartsWith("node:", StringComparison.OrdinalIgnoreCase))
            _ = JsonFiddlerConnector.ResolveDataFile(path);
    }

    public GateEvaluation Evaluate(CancellationToken token = default, WorkflowData? input = null)
    {
        ValidateSettings(Settings, TypeName == "branch");
        // Read each file once per evaluation so conditions share the same snapshot.
        var files = new Dictionary<string, List<JsonObject>>(StringComparer.OrdinalIgnoreCase);
        List<JsonObject> Read(string path)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(path))
            {
                var incoming = (input ?? new WorkflowData()).RequireSingle();
                return incoming["table"]!.AsArray().Select(row => row!.AsObject()).ToList();
            }
            var resolved = JsonFiddlerConnector.ResolveDataFile(path);
            if (files.TryGetValue(resolved, out var cached)) return cached;
            if (new FileInfo(resolved).Length > 32 * 1024 * 1024) throw new InvalidOperationException("Gate input files are limited to 32 MB each.");
            var payload = JsonStore.ValidateTable(JsonStore.ReadJsonFile(resolved));
            var rows = payload["table"]!.AsArray().Select(row => row!.AsObject()).ToList();
            files.Add(resolved, rows);
            return rows;
        }
        var results = new List<GateConditionResult>();
        foreach (var c in Settings.Conditions)
        {
            token.ThrowIfCancellationRequested();
            var number = results.Count + 1;
            try
            {
                if (c.Mode == "file_exists")
                {
                    var exists = File.Exists(AppPaths.Resolve(c.Value.Trim(), AppPaths.ProjectDirectory));
                    results.Add(new(number, exists, exists ? "File exists." : "File was not found."));
                    continue;
                }
                var left = Read(c.LeftPath);
                var unary = c.Operator is "is_empty" or "is_not_empty";
                var right = !unary && c.RightSource == "data" ? Read(c.RightPath) : null;
                bool passed;
                string detail;
                if (c.Mode is "table" or "row")
                {
                    string Key(JsonNode? node)
                    {
                        token.ThrowIfCancellationRequested();
                        if (node is null) return "null";
                        if (node is JsonObject obj) return "{" + string.Join(",", obj.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p.Key) + ":" + Key(p.Value))) + "}";
                        if (node is JsonArray array) return "[" + string.Join(",", array.Select(Key)) + "]";
                        if (node is JsonValue value && value.TryGetValue<string>(out var text)) return JsonSerializer.Serialize(c.CaseSensitive ? text : text.ToUpperInvariant());
                        var raw = node.ToJsonString();
                        return decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var numeric) ? numeric.ToString("G29", CultureInfo.InvariantCulture) : raw;
                    }
                    bool equal;
                    if (c.Mode == "row") equal = Key(Row(left, c.LeftRow)) == Key(Row(right!, c.RightRow));
                    else
                    {
                        IEnumerable<string> leftKeys = left.Select(Key).ToArray(), rightKeys = right!.Select(Key).ToArray();
                        if (c.IgnoreRowOrder) { leftKeys = leftKeys.Order(StringComparer.Ordinal); rightKeys = rightKeys.Order(StringComparer.Ordinal); }
                        equal = leftKeys.SequenceEqual(rightKeys);
                    }
                    passed = c.Operator == "equals" ? equal : !equal;
                    detail = passed ? "comparison matched." : "comparison did not match.";
                }
                else if (c.Mode == "column")
                {
                    // Validate every selected cell even for 'any', so missing fields never get hidden by a match.
                    var lhs = left.Select(r => Cell(r, c.LeftColumn)).ToList();
                    var rhs = right?.Select(r => Cell(r, c.RightColumn)).ToList();
                    if (rhs is not null && lhs.Count != rhs.Count) { passed = false; detail = "columns have different row counts."; }
                    else
                    {
                        var matches = 0;
                        var literal = unary || rhs is not null ? null : Literal(c);
                        for (var i = 0; i < lhs.Count; i++)
                        {
                            token.ThrowIfCancellationRequested();
                            if (Compare(lhs[i], rhs is null ? literal : rhs[i], c)) matches++;
                        }
                        passed = lhs.Count > 0 && (c.Match == "all" ? matches == lhs.Count : c.Match == "any" ? matches > 0 : matches == 0);
                        detail = $"{matches} of {lhs.Count} rows matched ({c.Match}).";
                    }
                }
                else
                {
                    var lhs = c.Mode == "row_count" ? JsonValue.Create(left.Count) : Cell(Row(left, c.LeftRow), c.LeftColumn);
                    var rhs = unary ? null : right is null ? Literal(c) : c.Mode == "row_count" ? JsonValue.Create(right.Count) : Cell(Row(right, c.RightRow), c.RightColumn);
                    passed = Compare(lhs, rhs, c);
                    detail = passed ? "comparison matched." : "comparison did not match.";
                }
                results.Add(new(number, passed, detail));
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or JsonException)
            { throw new InvalidOperationException($"Gate condition {number}: {ex.Message}", ex); }
        }
        return new(Settings.Combine == "all" ? results.All(r => r.Passed) : results.Any(r => r.Passed), results);
    }

    private static JsonObject Row(List<JsonObject> rows, int row) => row <= rows.Count ? rows[row - 1] : throw new InvalidOperationException($"Row {row} does not exist ({rows.Count} rows).");
    private static JsonNode? Cell(JsonObject row, string column) => row.TryGetPropertyValue(column, out var value) ? value : throw new InvalidOperationException($"Column '{column}' does not exist. Column names are case-sensitive.");
    private static JsonNode? Literal(GateCondition c)
    {
        if (c.Mode == "row_count" || c.ValueType == "number") return JsonValue.Create(Number(JsonValue.Create(c.Value)));
        return c.ValueType switch
        {
            "null" => null,
            "boolean" => JsonValue.Create(Boolean(JsonValue.Create(c.Value))),
            _ => JsonValue.Create(c.Value)
        };
    }
    private static string Text(JsonNode? node) => node is null ? "" : node is JsonValue ? JsonStore.JsonValueToText(node) : throw new InvalidOperationException("Use row or table comparison for structured values.");
    private static decimal Number(JsonNode? node) => node is not null && decimal.TryParse(Text(node), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : throw new InvalidOperationException("A compared value is not a valid number.");
    private static bool Boolean(JsonNode? node) => node is not null && bool.TryParse(Text(node), out var value) ? value : throw new InvalidOperationException("A compared value is not true or false.");
    private static bool Compare(JsonNode? left, JsonNode? right, GateCondition c)
    {
        if (c.Operator is "is_empty" or "is_not_empty")
        {
            var empty = left is null || Text(left).Length == 0;
            return c.Operator == "is_empty" ? empty : !empty;
        }
        var type = c.Mode == "row_count" ? "number" : c.ValueType;
        var comparison = c.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (c.Operator is "contains" or "not_contains" or "starts_with" or "ends_with")
        {
            if (left is null || right is null) return false;
            var a = Text(left); var b = Text(right);
            return c.Operator switch { "contains" => a.Contains(b, comparison), "not_contains" => !a.Contains(b, comparison), "starts_with" => a.StartsWith(b, comparison), _ => a.EndsWith(b, comparison) };
        }
        // Null is distinct from an empty string; ordered comparisons cannot pass on null.
        if (left is null || right is null || type == "null")
        {
            var equal = left is null && right is null;
            return c.Operator == "equals" ? equal : c.Operator == "not_equals" && !equal;
        }
        var order = type switch { "number" => Number(left).CompareTo(Number(right)), "boolean" => Boolean(left).CompareTo(Boolean(right)), _ => string.Compare(Text(left), Text(right), comparison) };
        return c.Operator switch { "equals" => order == 0, "not_equals" => order != 0, "greater_than" => order > 0, "greater_or_equal" => order >= 0, "less_than" => order < 0, "less_or_equal" => order <= 0, _ => false };
    }
}

public sealed class GateConnectorDefinition : ConnectorDefinition<GateSettings>
{
    public override string Type => "gate";
    public override string DisplayName => "Gate";
    public override ComponentCategory Category => ComponentCategory.System;
    public override string EditorKind => "gate";
    public override string HelpText => "Check cells, columns, rows or tables before opening this branch. A closed gate skips downstream nodes. Evaluates incoming workflow records or explicitly selected files once each run; it does not wait for data to change.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[] { new ConfigField("conditions", "Conditions", FieldKind.Multiline) };
    public override IReadOnlyList<FlowAction> Actions { get; } = new[] { new FlowAction("gate_check", "Check gate") };
    public override ConnectorBase Create(ConnectorInstance instance) => new GateConnector(instance);
}
