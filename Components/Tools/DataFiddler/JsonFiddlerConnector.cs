using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace IncoConnector;

public sealed class JsonFiddlerSettings : ConnectorSettings
{
    [JsonPropertyName("input_paths")] public List<string> InputPaths { get; set; } = new();
    [JsonPropertyName("operations")] public List<JsonFiddlerOperation> Operations { get; set; } = new();
    [JsonPropertyName("merge_mode")] public string MergeMode { get; set; } = "append";
    [JsonPropertyName("join_left_key")] public string JoinLeftKey { get; set; } = "";
    [JsonPropertyName("join_right_key")] public string JoinRightKey { get; set; } = "";
    [JsonPropertyName("join_type")] public string JoinType { get; set; } = "left";
    [JsonPropertyName("append_columns")] public List<FiddlerColumnMapping> AppendColumns { get; set; } = new();
}

public sealed class FiddlerColumnMapping
{
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [JsonPropertyName("source_id")] public string SourceId { get; set; } = "";
    [JsonPropertyName("input_column")] public string InputColumn { get; set; } = "";
    [JsonPropertyName("output_column")] public string OutputColumn { get; set; } = "";
}

public sealed class JsonFiddlerOperation
{
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [JsonPropertyName("type")] public string Type { get; set; } = "filter";
    [JsonPropertyName("field")] public string Field { get; set; } = "";
    [JsonPropertyName("fields")] public List<string> Fields { get; set; } = new();
    [JsonPropertyName("target_field")] public string TargetField { get; set; } = "";
    [JsonPropertyName("operator")] public string Operator { get; set; } = "equals";
    [JsonPropertyName("value")] public string Value { get; set; } = "";
    [JsonPropertyName("value_type")] public string ValueType { get; set; } = "string";
    [JsonPropertyName("descending")] public bool Descending { get; set; }
    [JsonPropertyName("count")] public int Count { get; set; } = 100;
    [JsonPropertyName("range_start")] public int RangeStart { get; set; } = 1;
    [JsonPropertyName("range_end")] public int RangeEnd { get; set; } = 1;
}

public sealed class JsonFiddlerConnector(ConnectorInstance config) : ConnectorBase<JsonFiddlerSettings>(config)
{
    private static readonly StringComparer FieldComparer = StringComparer.OrdinalIgnoreCase;
    public override string TypeName => "json_fiddler";

    public override JsonObject FetchJson() =>
        throw new InvalidOperationException("Data Fiddler requires incoming workflow records. Connect a data-producing node and run the workflow.");

    public override async Task<ComponentExecutionResult> ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
    {
        if (step.Action != "fetch_to_json") return await base.ExecuteAsync(step, nodeId, input, token);
        var payload = await Task.Run(() => Transform(ReadInputs(input)), token).WaitAsync(OperationTimeout, token);
        token.ThrowIfCancellationRequested();
        return new(WorkflowData.From(nodeId, payload), $"Transformed {payload["table"]!.AsArray().Count} row(s) in memory.");
    }

    private List<JsonObject> ReadInputs(WorkflowData input)
    {
        if (input.Inputs.Count == 0) throw new InvalidOperationException("Data Fiddler requires incoming workflow records.");
        static List<JsonObject> Rows(JsonObject payload) =>
            payload["table"]!.AsArray().Select(row => (JsonObject)row!.DeepClone()).ToList();
        if (input.Inputs.Count == 1) return Rows(input.Inputs.Values.Single());

        // Older workflows may include file paths. Only named workflow inputs are eligible.
        var configured = Settings.InputPaths.Where(path => path.StartsWith("node:", StringComparison.OrdinalIgnoreCase))
            .Select(path => path[5..]).Distinct(FieldComparer).Where(input.Inputs.ContainsKey).ToArray();
        if (Settings.MergeMode == "select" && configured.Length != 1)
            throw new InvalidOperationException("Choose one available incoming stream for the single-stream mode.");
        var sources = configured.Length > 0 ? configured : input.Inputs.Keys.ToArray();
        if (Settings.MergeMode is null or "" or "append")
        {
            var rows = input.Inputs.Keys.SelectMany(id => MapAppendColumns(id, Rows(input.Inputs[id]))).ToList();
            var columns = rows.SelectMany(row => row.Select(cell => cell.Key)).Distinct(StringComparer.Ordinal).ToArray();
            foreach (var row in rows)
                foreach (var column in columns)
                    row.TryAdd(column, null);
            return rows;
        }
        return MergeSources(sources.Select(id => Rows(input.Inputs[id])).ToList());
    }

    private IEnumerable<JsonObject> MapAppendColumns(string sourceId, List<JsonObject> rows)
    {
        var mappings = Settings.AppendColumns.Where(mapping => FieldComparer.Equals(mapping.SourceId, sourceId) &&
            !string.IsNullOrWhiteSpace(mapping.InputColumn)).ToArray();
        if (mappings.Length == 0) return rows;
        var columns = mappings.Select(mapping => (Input: mapping.InputColumn.Trim(),
            Output: string.IsNullOrWhiteSpace(mapping.OutputColumn) ? mapping.InputColumn.Trim() : mapping.OutputColumn.Trim())).ToArray();
        if (columns.Select(column => column.Output).Distinct(FieldComparer).Count() != columns.Length)
            throw new InvalidOperationException("Use each output column name only once per input stream.");
        return rows.Select(row =>
        {
            var result = new JsonObject();
            foreach (var (input, output) in columns)
                result.Add(output, GetField(row, input)?.DeepClone());
            return result;
        });
    }

    private List<JsonObject> MergeSources(List<List<JsonObject>> sources)
    {
        if (Settings.MergeMode == "select")
        {
            return sources[0];
        }
        if (Settings.MergeMode != "join") throw new InvalidOperationException($"Unsupported merge mode '{Settings.MergeMode}'.");
        if (sources.Count < 2) throw new InvalidOperationException("Join columns requires at least two incoming streams.");
        if (string.IsNullOrWhiteSpace(Settings.JoinLeftKey) || string.IsNullOrWhiteSpace(Settings.JoinRightKey))
            throw new InvalidOperationException("Choose a join key for both the left and right input.");
        if (Settings.JoinType is not ("left" or "inner" or "full")) throw new InvalidOperationException("Join type must be left, inner, or full.");
        var result = sources[0].Select(row => (JsonObject)row.DeepClone()).ToList();
        foreach (var rightRows in sources.Skip(1))
        {
            var leftColumns = result.FirstOrDefault()?.Select(cell => cell.Key).ToArray() ?? [];
            var columnNames = leftColumns.ToHashSet(StringComparer.Ordinal);
            var rightColumns = new List<(string Source, string Output)>();
            if (rightRows.FirstOrDefault() is { } firstRight)
                foreach (var (column, _) in firstRight)
                {
                    var target = column;
                    if (columnNames.Contains(target))
                    {
                        target = $"{column}_right";
                        var suffix = 2;
                        while (columnNames.Contains(target)) target = $"{column}_right{suffix++}";
                    }
                    columnNames.Add(target);
                    rightColumns.Add((column, target));
                }

            JsonObject JoinRows(JsonObject? left, JsonObject? right)
            {
                var row = new JsonObject();
                foreach (var column in leftColumns) row[column] = left?[column]?.DeepClone();
                foreach (var (source, output) in rightColumns) row[output] = right?[source]?.DeepClone();
                return row;
            }

            var rightByKey = rightRows.GroupBy(row => JsonStore.JsonValueToText(GetField(row, Settings.JoinRightKey)), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);
            var matched = new HashSet<JsonObject>();
            var joined = new List<JsonObject>();
            foreach (var left in result)
            {
                var key = JsonStore.JsonValueToText(GetField(left, Settings.JoinLeftKey));
                if (key.Length > 0 && rightByKey.TryGetValue(key, out var matches))
                    foreach (var right in matches) { joined.Add(JoinRows(left, right)); matched.Add(right); }
                else if (Settings.JoinType is "left" or "full") joined.Add(JoinRows(left, null));
            }
            if (Settings.JoinType == "full")
                foreach (var row in rightRows.Where(row => !matched.Contains(row))) joined.Add(JoinRows(null, row));
            result = joined;
        }
        return result;
    }

    private JsonObject Transform(List<JsonObject> records)
    {
        foreach (var operation in Settings.Operations)
        {
            records = operation.Type switch
            {
                "filter" => records.Where(record => Matches(record, operation)).ToList(),
                "delete_records" => records.Where(record => !Matches(record, operation)).ToList(),
                "remove_rows_range" => RemoveRowsRange(records, operation),
                "remove_columns" => Apply(records, record => RemoveColumns(record, operation)),
                "remove_columns_range" => RemoveColumnsRange(records, operation),
                "remove_empty_columns" => RemoveEmptyColumns(records),
                "rename_field" => Apply(records, record => RenameField(record, operation.Field, operation.TargetField)),
                "set_value" => Apply(records, record => SetField(record, operation.Field, ParseValue(operation.Value, operation.ValueType))),
                "sort" => Sort(records, operation),
                "limit" => records.Take(Math.Max(0, operation.Count)).ToList(),
                "distinct" => Distinct(records, operation.Field),
                _ => throw new InvalidOperationException($"Unsupported Data Fiddler operation '{operation.Type}'.")
            };
        }

        return new JsonObject { ["table"] = new JsonArray(records.Select(record => (JsonNode)record).ToArray()) };
    }

    public static string ResolveDataFile(string configuredPath)
    {
        var resolved = AppPaths.ResolveProjectFile(configuredPath);
        if (!Path.GetExtension(resolved).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a JSON file in the project folder.");
        return resolved;
    }

    private static List<JsonObject> Apply(List<JsonObject> records, Action<JsonObject> operation)
    { foreach (var record in records) operation(record); return records; }

    private static bool Matches(JsonObject record, JsonFiddlerOperation operation)
    {
        var value = GetField(record, operation.Field);
        var actual = JsonStore.JsonValueToText(value);
        var expected = operation.Value;
        return operation.Operator switch
        {
            "equals" => actual.Equals(expected, StringComparison.OrdinalIgnoreCase),
            "not_equals" => !actual.Equals(expected, StringComparison.OrdinalIgnoreCase),
            "contains" => actual.Contains(expected, StringComparison.OrdinalIgnoreCase),
            "not_contains" => !actual.Contains(expected, StringComparison.OrdinalIgnoreCase),
            "starts_with" => actual.StartsWith(expected, StringComparison.OrdinalIgnoreCase),
            "ends_with" => actual.EndsWith(expected, StringComparison.OrdinalIgnoreCase),
            "is_empty" => string.IsNullOrWhiteSpace(actual),
            "is_not_empty" => !string.IsNullOrWhiteSpace(actual),
            "greater_than" => Compare(actual, expected) > 0,
            "less_than" => Compare(actual, expected) < 0,
            _ => throw new InvalidOperationException($"Unsupported comparison operator '{operation.Operator}'.")
        };
    }

    private static int Compare(string left, string right)
    {
        if (decimal.TryParse(left, NumberStyles.Any, CultureInfo.InvariantCulture, out var leftNumber) &&
            decimal.TryParse(right, NumberStyles.Any, CultureInfo.InvariantCulture, out var rightNumber))
            return leftNumber.CompareTo(rightNumber);
        return StringComparer.OrdinalIgnoreCase.Compare(left, right);
    }

    private static JsonNode? GetField(JsonObject record, string field)
    { var pair = record.FirstOrDefault(item => FieldComparer.Equals(item.Key, field)); return pair.Key is null ? null : pair.Value; }

    private static string? FindField(JsonObject record, string field)
    { var pair = record.FirstOrDefault(item => FieldComparer.Equals(item.Key, field)); return pair.Key; }

    private static void RemoveColumns(JsonObject record, JsonFiddlerOperation operation)
    {
        var targets = operation.Fields
            .Concat(ParseFieldNames(operation.Field))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (targets.Count == 0) return;
        foreach (var key in record.Where(pair => targets.Contains(pair.Key)).Select(pair => pair.Key).ToList())
            record.Remove(key);
    }

    private static List<JsonObject> RemoveRowsRange(List<JsonObject> records, JsonFiddlerOperation operation)
    {
        var (start, end) = NormalizeRange(operation);
        return records.Where((_, index) => index + 1 < start || index + 1 > end).ToList();
    }

    private static List<JsonObject> RemoveColumnsRange(List<JsonObject> rows, JsonFiddlerOperation operation)
    {
        var (start, end) = NormalizeRange(operation);
        var columns = rows.FirstOrDefault()?.Select(cell => cell.Key).Skip(start - 1).Take(end - start + 1).ToArray() ?? [];
        return Apply(rows, row =>
        {
            foreach (var column in columns) row.Remove(column);
        });
    }

    private static List<JsonObject> RemoveEmptyColumns(List<JsonObject> records)
    {
        var columns = records.SelectMany(record => record.Select(pair => pair.Key))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var column in columns.ToList())
        {
            if (records.Any(record => record.Any(pair =>
                    FieldComparer.Equals(pair.Key, column) && !IsEmptyValue(pair.Value))))
                continue;
            foreach (var record in records)
                foreach (var key in record.Where(pair => FieldComparer.Equals(pair.Key, column))
                             .Select(pair => pair.Key).ToList())
                    record.Remove(key);
        }
        return records;
    }

    private static bool IsEmptyValue(JsonNode? value) =>
        value is null || value is JsonValue jsonValue &&
        jsonValue.TryGetValue<string>(out var text) && string.IsNullOrWhiteSpace(text);

    private static (int Start, int End) NormalizeRange(JsonFiddlerOperation operation)
    {
        var start = Math.Max(1, operation.RangeStart);
        var end = Math.Max(start, operation.RangeEnd);
        return (start, end);
    }

    private static HashSet<string> ParseFieldNames(string fieldList)
    {
        if (string.IsNullOrWhiteSpace(fieldList)) return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return fieldList
            .Split(['\r', '\n', ',', ';', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static void RenameField(JsonObject record, string field, string target)
    {
        if (string.IsNullOrWhiteSpace(target)) throw new InvalidOperationException("Rename field requires a new field name.");
        var existing = FindField(record, field); if (existing is null) return;
        var value = record[existing]?.DeepClone(); record.Remove(existing); record[target] = value;
    }

    private static void SetField(JsonObject record, string field, JsonNode? value)
    {
        if (string.IsNullOrWhiteSpace(field)) throw new InvalidOperationException("Set value requires a field name.");
        var existing = FindField(record, field); record[existing ?? field] = value?.DeepClone();
    }

    private static JsonNode? ParseValue(string value, string type) => type switch
    {
        "number" => decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var number)
            ? JsonValue.Create(number) : throw new InvalidOperationException($"'{value}' is not a valid number."),
        "boolean" => bool.TryParse(value, out var boolean)
            ? JsonValue.Create(boolean) : throw new InvalidOperationException($"'{value}' is not a valid boolean."),
        "null" => null,
        _ => JsonValue.Create(value)
    };

    private static List<JsonObject> Sort(List<JsonObject> records, JsonFiddlerOperation operation)
    {
        Comparison<JsonObject> comparison = (left, right) => Compare(
            JsonStore.JsonValueToText(GetField(left, operation.Field)), JsonStore.JsonValueToText(GetField(right, operation.Field)));
        records.Sort((left, right) => operation.Descending ? -comparison(left, right) : comparison(left, right));
        return records;
    }

    private static List<JsonObject> Distinct(List<JsonObject> records, string field)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return records.Where(record => seen.Add(string.IsNullOrWhiteSpace(field)
            ? record.ToJsonString() : JsonStore.JsonValueToText(GetField(record, field)))).ToList();
    }
}

public sealed class JsonFiddlerConnectorDefinition : ConnectorDefinition<JsonFiddlerSettings>
{
    public override ComponentCategory Category => ComponentCategory.Tool;
    public override string Type => "json_fiddler";
    public override string DisplayName => "Data Fiddler";
    public override string HelpText => "Prepare records with clear row and column actions: remove selected ranges, filter, rename, fill values, sort, and deduplicate.";
    public override string EditorKind => "json_fiddler";
    public override IReadOnlyList<ConfigField> Fields { get; } = Array.Empty<ConfigField>();
    public override IReadOnlyList<FlowAction> Actions { get; } = new[] { new FlowAction("fetch_to_json", "Transform records", DataBehavior: FlowDataBehavior.Merge) };
    public override ConnectorBase Create(ConnectorInstance instance) => new JsonFiddlerConnector(instance);
}
