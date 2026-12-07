using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IncoConnector;

public static class JsonStore
{
    public static JsonNode ReadJsonFile(string path) => JsonNode.Parse(File.ReadAllText(path)) ?? new JsonObject();

    public static void WriteJsonFile(string path, JsonNode payload)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, payload.ToJsonString(AppPaths.JsonOptions), Encoding.UTF8);
    }

    public static JsonObject ValidateTable(JsonNode? payload)
    {
        if (payload is not JsonObject obj || obj.Count != 1 || obj["table"] is not JsonArray rows)
            throw new InvalidOperationException("Expected a JSON object containing a single 'table' array.");

        var columns = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var index = 0; index < rows.Count; index++)
        {
            var rowNumber = index + 1;
            if (rows[index] is not JsonObject row)
                throw new InvalidOperationException($"Table row {rowNumber} must be a JSON object.");

            if (index == 0)
                foreach (var column in row.Select(cell => cell.Key))
                    columns.Add(column, null);

            foreach (var (column, value) in row)
            {
                if (string.IsNullOrWhiteSpace(column))
                    throw new InvalidOperationException($"Table row {rowNumber} has an unnamed column.");
                if (!columns.TryGetValue(column, out var expectedType))
                    throw new InvalidOperationException($"Table row {rowNumber} has unexpected column '{column}'.");

                if (value is null) continue;
                var type = value.GetValueKind() switch
                {
                    JsonValueKind.String => "string",
                    JsonValueKind.Number => "number",
                    JsonValueKind.True or JsonValueKind.False => "boolean",
                    _ => throw new InvalidOperationException($"Table row {rowNumber}, column '{column}' must be a scalar value or null.")
                };
                if (expectedType is null)
                    columns[column] = type;
                else if (type != expectedType)
                    throw new InvalidOperationException($"Table row {rowNumber}, column '{column}' must be {expectedType}; found {type}.");
            }

            if (row.Count != columns.Count)
            {
                var missing = columns.Keys.First(column => !row.ContainsKey(column));
                throw new InvalidOperationException($"Table row {rowNumber} is missing column '{missing}'.");
            }
        }
        return obj;
    }

    public static string JsonValueToText(JsonNode? value)
    {
        if (value is null) return "";
        if (value is JsonValue jsonValue)
        {
            if (jsonValue.TryGetValue<string>(out var s)) return s;
            if (jsonValue.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            return jsonValue.ToJsonString();
        }
        return value.ToJsonString();
    }
}
