using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace IncoConnector;

public sealed record ConnectorColumnPreview(string Name, string Type, JsonNode? Example, bool Nullable, bool Nested, bool Missing);
public sealed record ConnectorStagePreview(int RowCount, JsonArray Rows, IReadOnlyList<ConnectorColumnPreview> Columns, string[] Warnings, int WarningCount);
public sealed class ConnectorPipelinePreview
{
    public string? Incoming { get; set; }
    public string? Raw { get; set; }
    public string[] Paths { get; set; } = [];
    public ConnectorStagePreview? Standard { get; set; }
    public ConnectorStagePreview? Types { get; set; }
    public ConnectorStagePreview? Semantics { get; set; }
    public string? StructureStatus { get; set; }
    public string? GeneratedSchema { get; set; }
    public string? ValidationError { get; set; }
    public bool Valid { get; set; }
    public int? FailedStage { get; set; }
    public string? StageError { get; set; }
}

public sealed record ConnectorPipelineResult(ConnectorPipelinePreview Preview, JsonObject? Table);
public sealed class ConnectorValidationException(string message, bool blockWorkflow) : InvalidOperationException(message)
{
    public bool BlockWorkflow { get; } = blockWorkflow;
}

public static class ConnectorPipeline
{
    public static bool Supports(string type) => type is "api" or "excel" or "sql" or "adx" or "runpltsim" or "run_external_program" or "read_data";
    public static bool IsDataAction(string type, string action) => Supports(type) && action == (type switch
    {
        "read_data" => "read_data",
        "run_external_program" => "wait_for_response",
        _ => "fetch_to_json"
    });

    public static string InputKey(string type) => (type == "runpltsim" ? "plantsim" : type) + "_input";

    public static JsonArray InputRows(string type, JsonNode? payload)
    {
        if (payload is JsonObject { Count: 1 } obj)
        {
            if (obj.TryGetPropertyValue(InputKey(type), out var wrapped) && wrapped is JsonArray ||
                obj.TryGetPropertyValue("table", out wrapped) && wrapped is JsonArray)
                payload = wrapped;
        }
        return payload switch
        {
            JsonArray rows => (JsonArray)rows.DeepClone(),
            null => new JsonArray(),
            _ => new JsonArray(payload.DeepClone())
        };
    }

    internal static JsonNode? SourceValue(object? value) => value switch
    {
        null or DBNull => null,
        JsonNode node => node.DeepClone(),
        JsonElement element => JsonNode.Parse(element.GetRawText()),
        byte[] binary => JsonValue.Create(Convert.ToBase64String(binary)),
        DateTime date => JsonValue.Create(date.ToString("O", CultureInfo.InvariantCulture)),
        DateTimeOffset date => JsonValue.Create(date.ToString("O", CultureInfo.InvariantCulture)),
        float number when !float.IsFinite(number) => JsonValue.Create(number.ToString(CultureInfo.InvariantCulture)),
        double number when !double.IsFinite(number) => JsonValue.Create(number.ToString(CultureInfo.InvariantCulture)),
        bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal => JsonSerializer.SerializeToNode(value),
        _ => JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture))
    };

    public static async Task<ConnectorPipelineResult> EvaluateAsync(string type, JsonArray input,
        ConnectorPipelineSettings settings, int through, CancellationToken token, bool live = false, bool describe = false)
    {
        var preview = new ConnectorPipelinePreview();
        if (describe || live || through <= 1)
            preview.Incoming = Display(new JsonObject { [InputKey(type)] = live
                ? new JsonArray(input.Take(1).Select(value => value?.DeepClone()).ToArray()) : input.DeepClone() });
        if (describe) preview.Paths = Paths(input);
        if (through == 0) return new(preview, null);

        JsonArray rows;
        var stage = 1;
        var warnings = new ConversionWarnings();
        try
        {
            rows = await ShapeAsync(input, settings.Structure, token);
            preview.Standard = Summarize(rows, warnings, live);
            preview.StructureStatus = StructureStatus(preview.Standard);
            if (settings.Structure.KeepRaw && (live || through == 1))
                preview.Raw = Display(new JsonObject { ["raw"] = Remainder(input, settings.Structure, live) });
            if (through == 1) return new(preview, null);

            stage = 2;
            ApplyTypes(rows, settings.Types, warnings, token);
            preview.Types = Summarize(rows, warnings, live);
            if (through == 2) return new(preview, null);

            stage = 3;
            await ApplySemanticsAsync(rows, settings.Semantics, warnings, token);
            preview.Semantics = Summarize(rows, warnings, live);
            if (through == 3) return new(preview, null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException or JsonException or TimeoutException)
        {
            preview.FailedStage = stage;
            preview.StageError = ex.Message;
            return new(preview, null);
        }

        var table = new JsonObject { ["table"] = rows };
        try
        {
            JsonStore.ValidateTable(table);
            var schema = BuildSchema(settings.Validation);
            preview.GeneratedSchema = live ? null : schema.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            ValidateSchema(table, JsonSchema.FromText(schema.ToJsonString()));
            if (live && string.IsNullOrWhiteSpace(settings.Validation.Schema))
                throw new InvalidOperationException("Save a schema on the Validation tab before running this connector.");
            if (!string.IsNullOrWhiteSpace(settings.Validation.AdvancedSchema))
                ValidateSchema(table, JsonSchema.FromText(settings.Validation.AdvancedSchema));
            preview.Valid = true;
            return new(preview, table);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or JsonException or JsonSchemaException)
        {
            preview.ValidationError = ex.Message;
            return new(preview, null);
        }
    }

    private static async Task<JsonArray> ShapeAsync(JsonArray input, ConnectorStructureSettings settings, CancellationToken token)
    {
        if (settings.Model != "table") throw new InvalidOperationException("Choose the Table data model.");
        var selected = string.IsNullOrWhiteSpace(settings.Language)
            ? Select(input, settings.Path)
            : await ConnectorConversionScript.RunAsync(settings.Language, settings.Script, input, false, token);
        var rows = selected switch
        {
            JsonArray array => (JsonArray)array.DeepClone(),
            JsonObject row => new JsonArray(row.DeepClone()),
            _ => throw new InvalidOperationException("Select an array of rows or a row object.")
        };
        var drop = settings.DropColumns.ToHashSet(StringComparer.Ordinal);
        var columns = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var item in rows)
        {
            token.ThrowIfCancellationRequested();
            if (item is not JsonObject row) throw new InvalidOperationException("Each selected row must be a JSON object.");
            foreach (var (name, value) in row)
                columns[name] = value is not null || columns.GetValueOrDefault(name);
        }
        if (settings.DropAllNull)
            foreach (var (name, hasValue) in columns)
                if (!hasValue) drop.Add(name);
        foreach (var item in rows)
        {
            var row = item!.AsObject();
            foreach (var name in drop) row.Remove(name);
            if (settings.FillMissing)
                foreach (var name in columns.Keys)
                    if (!drop.Contains(name)) row.TryAdd(name, null);
        }
        return rows;
    }

    private static JsonNode? Select(JsonNode root, string path)
    {
        JsonNode? selected = root;
        foreach (var segment in Segments(path))
        {
            if (selected is JsonObject obj && obj.TryGetPropertyValue(segment, out var value)) selected = value;
            else if (selected is JsonArray array && int.TryParse(segment, out var index) && index >= 0 && index < array.Count) selected = array[index];
            else throw new InvalidOperationException($"The data path '{path}' was not found.");
        }
        return selected;
    }

    private static string[] Segments(string path)
    {
        if (string.IsNullOrEmpty(path)) return [];
        if (!path.StartsWith('/')) throw new InvalidOperationException("The data path must start with '/'.");
        return path[1..].Split('/').Select(segment => segment.Replace("~1", "/").Replace("~0", "~")).ToArray();
    }

    private static string[] Paths(JsonArray input)
    {
        var paths = new List<string>();
        void Visit(JsonNode? node, string path, int depth)
        {
            if (paths.Count >= 140 || depth > 30 || node is not (JsonArray or JsonObject)) return;
            paths.Add(path);
            if (node is JsonArray array)
                Visit(array.FirstOrDefault(), path + "/0", depth + 1);
            else
                foreach (var (key, value) in node.AsObject())
                    Visit(value, path + "/" + key.Replace("~", "~0").Replace("/", "~1"), depth + 1);
        }
        Visit(input, "", 0);
        return paths.ToArray();
    }

    private static JsonArray Remainder(JsonArray input, ConnectorStructureSettings settings, bool live)
    {
        var copy = (JsonArray)input.DeepClone();
        if (string.IsNullOrWhiteSpace(settings.Language))
        {
            var parts = Segments(settings.Path);
            if (parts.Length == 0) return new JsonArray();
            var parentPath = settings.Path[..settings.Path.LastIndexOf('/')];
            var parent = Select(copy, parentPath);
            if (parent is JsonObject obj) obj.Remove(parts[^1]);
            else if (parent is JsonArray array && int.TryParse(parts[^1], out var index)) array.RemoveAt(index);
        }
        return live ? new JsonArray(copy.FirstOrDefault()?.DeepClone()) : copy;
    }

    private static void ApplyTypes(JsonArray rows, Dictionary<string, string> types, ConversionWarnings warnings, CancellationToken token)
    {
        for (var index = 0; index < rows.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[index]!.AsObject();
            foreach (var (name, type) in types)
                if (row.TryGetPropertyValue(name, out var value))
                    row[name] = TryConvert(value, type, name, index, warnings);
        }
    }

    private static async Task ApplySemanticsAsync(JsonArray rows, List<ConnectorSemanticRule> rules,
        ConversionWarnings warnings, CancellationToken token)
    {
        foreach (var rule in rules)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(rule.Output)) throw new InvalidOperationException("Enter an output column name for each semantic rule.");
            var targets = rows.Select((item, index) => (Row: item!.AsObject(), Index: index))
                .Where(item => item.Row.ContainsKey(rule.Column)).ToArray();
            if (targets.Length == 0 && rows.Count > 0) throw new InvalidOperationException($"Source column '{rule.Column}' was not found.");
            if (rule.Output != rule.Column && rows.Any(item => item!.AsObject().ContainsKey(rule.Output)))
                throw new InvalidOperationException($"Column '{rule.Output}' already exists.");
            if (rule.KeepSource && rule.Output == rule.Column)
                throw new InvalidOperationException("A derived column needs a different name from its source.");

            JsonArray? results = null;
            if (!string.IsNullOrWhiteSpace(rule.Language))
            {
                var values = new JsonArray(targets.Select(item => item.Row[rule.Column]?.DeepClone()).ToArray());
                results = (await ConnectorConversionScript.RunAsync(rule.Language, rule.Script, values, true, token))?.AsArray();
                if (results?.Count != targets.Length) throw new InvalidOperationException("The conversion returned an unexpected number of results.");
            }
            for (var i = 0; i < targets.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var (row, index) = targets[i];
                var original = row[rule.Column];
                var value = original;
                if (results is not null && results[i]?["ok"]?.GetValue<bool>() != true)
                    warnings.Add(index, rule.Column, results[i]?["error"]?.GetValue<string>() ?? "The function failed.");
                else
                {
                    if (results is not null) value = results[i]?["value"];
                    var warningCount = warnings.Count;
                    value = TryConvert(value, rule.Type, rule.Column, index, warnings);
                    if (warnings.Count != warningCount) value = original;
                }
                if (!rule.KeepSource && rule.Output != rule.Column) row.Remove(rule.Column);
                row[rule.Output] = value?.DeepClone();
            }
        }
    }

    private static JsonNode? TryConvert(JsonNode? value, string type, string name, int index, ConversionWarnings warnings)
    {
        if (value is null || string.IsNullOrEmpty(type)) return value?.DeepClone();
        var current = CellType(value);
        if (current == type || (current == "integer" && type == "number")) return value.DeepClone();
        var text = JsonStore.JsonValueToText(value);
        var culture = CultureInfo.InvariantCulture;
        var converted = (current, type) switch
        {
            ("object" or "array", _) => null,
            (_, "string") => JsonValue.Create(text),
            ("boolean", "integer" or "number") => JsonValue.Create(text == "true" ? 1 : 0),
            (_, "integer") when decimal.TryParse(text, NumberStyles.Float, culture, out var integer) &&
                decimal.Truncate(integer) == integer => JsonValue.Create(integer),
            (_, "number") when decimal.TryParse(text, NumberStyles.Float, culture, out var number) => JsonValue.Create(number),
            (_, "number") when double.TryParse(text, NumberStyles.Float, culture, out var real) && double.IsFinite(real) => JsonValue.Create(real),
            (_, "boolean") when bool.TryParse(text, out var boolean) => JsonValue.Create(boolean),
            (_, "boolean") when text is "0" or "1" => JsonValue.Create(text == "1"),
            _ => (JsonNode?)null
        };
        if (converted is not null) return converted;
        warnings.Add(index, name, $"Could not convert to {type}. Kept the original value.");
        return value.DeepClone();
    }

    private static string CellType(JsonNode? value) => value?.GetValueKind() switch
    {
        null or JsonValueKind.Null => "null",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        JsonValueKind.Object => "object",
        JsonValueKind.Array => "array",
        JsonValueKind.Number => decimal.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
            decimal.Truncate(number) == number ? "integer" : "number",
        _ => "string"
    };

    private static ConnectorStagePreview Summarize(JsonArray rows, ConversionWarnings warnings, bool live)
    {
        var observed = new Dictionary<string, ColumnObservation>(StringComparer.Ordinal);
        foreach (var item in rows)
            foreach (var (name, value) in item!.AsObject())
            {
                if (!observed.TryGetValue(name, out var column)) observed[name] = column = new();
                var type = CellType(value);
                column.Count++;
                if (type == "null") column.Nullable = true;
                else column.Types.Add(type);
            }
        var first = rows.FirstOrDefault() as JsonObject;
        var columns = observed.Select(pair =>
        {
            var (name, data) = pair;
            if (data.Types.Contains("number")) data.Types.Remove("integer");
            return new ConnectorColumnPreview(name, data.Types.Count > 1 ? "mixed" : data.Types.FirstOrDefault() ?? "null",
                first is not null && first.TryGetPropertyValue(name, out var example) ? PreviewValue(example) : null,
                data.Nullable, data.Types.Contains("object") || data.Types.Contains("array"), data.Count != rows.Count);
        }).ToArray();
        return new(rows.Count, new JsonArray(rows.Take(live ? 1 : 8).Select(PreviewValue).ToArray()), columns,
            warnings.Messages.ToArray(), warnings.Count);
    }

    private static JsonNode? PreviewValue(JsonNode? value)
    {
        if (value is null) return null;
        var json = value.ToJsonString();
        return json.Length <= 8000 ? value.DeepClone() : JsonValue.Create(json[..8000] + "…");
    }

    private static string StructureStatus(ConnectorStagePreview stage)
    {
        if (stage.Columns.Any(column => column.Missing)) return "Rows have different columns.";
        if (stage.Columns.Any(column => string.IsNullOrWhiteSpace(column.Name) || column.Nested || column.Type == "mixed"))
            return "Table preview needs conversion.";
        return "Matches the table format";
    }

    public static JsonObject BuildSchema(ConnectorValidationSettings settings)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (var column in settings.Columns)
        {
            if (string.IsNullOrWhiteSpace(column.Name) || properties.ContainsKey(column.Name))
                throw new InvalidOperationException("Validation requires unique, nonblank column names.");
            if (column.Type is not ("string" or "integer" or "number" or "boolean"))
                throw new InvalidOperationException($"Choose a scalar type for column '{column.Name}'.");
            properties[column.Name] = new JsonObject
            {
                ["type"] = column.Nullable ? new JsonArray(column.Type, "null") : JsonValue.Create(column.Type)
            };
            required.Add(column.Name);
        }
        var rows = new JsonObject
        {
            ["type"] = "array",
            ["items"] = new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = required, ["additionalProperties"] = false }
        };
        if (settings.MinimumRows is int minimum)
        {
            if (minimum < 0) throw new InvalidOperationException("Minimum rows must be zero or more.");
            rows["minItems"] = minimum;
        }
        return new JsonObject
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["type"] = "object", ["properties"] = new JsonObject { ["table"] = rows },
            ["required"] = new JsonArray("table"), ["additionalProperties"] = false
        };
    }

    private static void ValidateSchema(JsonObject table, JsonSchema schema)
    {
        using var document = JsonDocument.Parse(table.ToJsonString());
        var result = schema.Evaluate(document.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (result.IsValid) return;
        var errors = (result.Details ?? []).Prepend(result).Where(item => !item.IsValid && item.Errors is { Count: > 0 })
            .OrderByDescending(item => item.InstanceLocation.ToString().Length)
            .SelectMany(item => item.Errors!.Select(error => $"{Location(item.InstanceLocation.ToString())} · {error.Key}: {error.Value}"))
            .Distinct().Take(5).ToArray();
        throw new InvalidOperationException(errors.Length == 0 ? "The table failed schema validation." : string.Join(Environment.NewLine, errors));
    }

    private static string Location(string pointer)
    {
        var parts = Segments(pointer);
        if (parts.Length < 2 || parts[0] != "table" || !int.TryParse(parts[1], out var row))
            return pointer.Length == 0 ? "Table package" : pointer;
        return parts.Length > 2 ? $"Row {row + 1}, column '{parts[2]}'" : $"Row {row + 1}";
    }

    private static string Display(JsonNode node)
    {
        var text = node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        return text.Length <= 48000 ? text : text[..48000] + "\n… preview shortened";
    }

    private sealed class ColumnObservation
    {
        public int Count { get; set; }
        public bool Nullable { get; set; }
        public HashSet<string> Types { get; } = [];
    }

    private sealed class ConversionWarnings
    {
        public int Count { get; private set; }
        public List<string> Messages { get; } = [];
        public void Add(int index, string column, string warning)
        {
            Count++;
            if (Messages.Count < 20) Messages.Add($"Row {index + 1}, column '{column}': {warning}");
        }
    }
}
