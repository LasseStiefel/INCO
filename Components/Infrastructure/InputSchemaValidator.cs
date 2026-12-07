using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace IncoConnector;

public static class InputSchemaValidator
{
    public static JsonObject Validate(JsonObject payload, DataCheckerSettings settings, string checkerName)
    {
        var normalized = JsonStore.ValidateTable(payload);
        var mode = (settings.InputSchemaMode ?? "none").Trim().ToLowerInvariant();
        if (mode == "none") return normalized;
        if (mode is not ("automatic" or "table" or "custom"))
            throw new InvalidOperationException($"{checkerName}: unsupported schema mode '{mode}'.");

        if (mode == "automatic" && string.IsNullOrWhiteSpace(settings.InputSchemaJson))
        {
            settings.InputSchemaJson = InferFromTable(normalized);
            settings.InputSchemaConfirmed = false;
            throw new InvalidOperationException($"{checkerName}: a schema proposal was generated from the input. Review and confirm it before running again.");
        }
        if (mode == "automatic" && !settings.InputSchemaConfirmed)
            throw new InvalidOperationException($"{checkerName}: review and confirm the generated schema before running.");

        var schemaText = mode == "table" ? BuildTableSchema(settings.InputSchemaColumns) : settings.InputSchemaJson;
        if (string.IsNullOrWhiteSpace(schemaText))
            throw new InvalidOperationException(mode == "automatic"
                ? $"{checkerName}: generate a schema from a sample and confirm it before running."
                : $"{checkerName}: configure a schema before running.");

        JsonSchema schema;
        try { schema = JsonSchema.FromText(schemaText); }
        catch (Exception ex)
        { throw new InvalidOperationException($"{checkerName}: schema is invalid JSON Schema: {ex.Message}", ex); }

        var rows = normalized["table"]!.AsArray();
        for (var index = 0; index < rows.Count; index++)
        {
            using var recordDocument = JsonDocument.Parse(rows[index]!.ToJsonString());
            var result = schema.Evaluate(recordDocument.RootElement);
            if (!result.IsValid)
            {
                var errors = result.Errors?.Select(pair => pair.Key + ": " + pair.Value).ToArray() ?? Array.Empty<string>();
                var detail = errors.Length == 0 ? "row does not match the configured schema" : string.Join("; ", errors.Take(4));
                throw new DataSchemaMismatchException($"{checkerName}: schema validation failed at row {index + 1}: {detail}.");
            }
        }
        return normalized;
    }

    public static string BuildTableSchema(IEnumerable<InputSchemaColumn> columns)
    {
        var selected = columns.Where(column => !string.IsNullOrWhiteSpace(column.Name)).ToList();
        if (selected.Count == 0) return "";
        if (selected.Select(column => column.Name.Trim()).Distinct(StringComparer.Ordinal).Count() != selected.Count)
            throw new InvalidOperationException("Table schema column names must be unique.");
        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (var column in selected)
        {
            var type = column.Type.Trim().ToLowerInvariant();
            if (type is not ("string" or "integer" or "number" or "boolean"))
                throw new InvalidOperationException($"Unsupported table schema type '{column.Type}'.");
            JsonNode typeNode = column.Nullable ? new JsonArray(JsonValue.Create(type), JsonValue.Create("null")) : JsonValue.Create(type)!;
            properties[column.Name.Trim()] = new JsonObject { ["type"] = typeNode };
            if (column.Required) required.Add(column.Name.Trim());
        }
        var schema = new JsonObject { ["$schema"] = "https://json-schema.org/draft/2020-12/schema", ["type"] = "object", ["properties"] = properties, ["additionalProperties"] = false };
        if (required.Count > 0) schema["required"] = required;
        return schema.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public static string InferFromTable(JsonObject payload)
    {
        var normalized = JsonStore.ValidateTable(payload);
        var rows = normalized["table"]!.AsArray();
        if (rows.Count == 0) throw new InvalidOperationException("A schema cannot be inferred from an empty table.");

        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (var (name, _) in rows[0]!.AsObject())
        {
            var types = rows.Select(row => InferType(row![name])).Distinct(StringComparer.Ordinal).ToList();
            if (types.Contains("number")) types.Remove("integer");
            JsonNode typeNode = types.Count == 1 ? JsonValue.Create(types[0])! : new JsonArray(types.Select(type => (JsonNode?)JsonValue.Create(type)).ToArray());
            properties[name] = new JsonObject { ["type"] = typeNode };
            required.Add(name);
        }
        var schema = new JsonObject { ["$schema"] = "https://json-schema.org/draft/2020-12/schema", ["type"] = "object", ["properties"] = properties, ["additionalProperties"] = false };
        if (required.Count > 0) schema["required"] = required;
        return schema.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string InferType(JsonNode? value) => value?.GetValueKind() switch
    {
        null => "null",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        JsonValueKind.Number => long.TryParse(value.ToJsonString(), out _) ? "integer" : "number",
        _ => "string"
    };
}
