using System.Globalization;
using System.Reflection;
using System.Text.Json.Serialization;

namespace IncoConnector;

public abstract class ConnectorSettings
{
    public object? GetValue(string key)
    {
        return FindProperty(key)?.GetValue(this);
    }

    public void SetValue(string key, object? value)
    {
        var property = FindProperty(key) ?? throw new InvalidOperationException($"Unknown connector setting '{key}'.");
        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        object converted = property.PropertyType == typeof(bool)
            ? text.Equals("true", StringComparison.OrdinalIgnoreCase) || text is "1" or "yes" or "on"
            : property.PropertyType == typeof(int)
                ? int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0
                : text;
        property.SetValue(this, converted);
    }

    private PropertyInfo? FindProperty(string key) => GetType().GetProperties().FirstOrDefault(property =>
        property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name.Equals(key, StringComparison.OrdinalIgnoreCase) == true);
}

public sealed class AdxSettings : ConnectorSettings
{
    [JsonPropertyName("cluster_url")] public string ClusterUrl { get; set; } = "";
    [JsonPropertyName("database_name")] public string DatabaseName { get; set; } = "";
    [JsonPropertyName("query")] public string Query { get; set; } = "MyTransformedView()\n| top 1 by timestamp_datetime desc";
    [JsonPropertyName("query_timeout_seconds")] public int QueryTimeoutSeconds { get; set; } = 120;
}

public sealed class ExcelSettings : ConnectorSettings
{
    [JsonPropertyName("file_path")] public string FilePath { get; set; } = "";
    [JsonPropertyName("sheet_name")] public string SheetName { get; set; } = "Sheet1";
    [JsonPropertyName("header_row")] public int HeaderRow { get; set; } = 1;
    [JsonPropertyName("remove_empty_columns")] public bool RemoveEmptyColumns { get; set; }
    [JsonPropertyName("read_timeout_seconds")] public int ReadTimeoutSeconds { get; set; } = 60;
}

public sealed class RunExternalProgramSettings : ConnectorSettings
{
    [JsonPropertyName("program_path")] public string ProgramPath { get; set; } = "";
    [JsonPropertyName("argument_file_path")] public string ArgumentFilePath { get; set; } = "";
    [JsonPropertyName("response_file_path")] public string ResponseFilePath { get; set; } = "";
    [JsonPropertyName("response_timeout_minutes")] public int ResponseTimeoutMinutes { get; set; } = 5;
}

public sealed class PythonSettings : ConnectorSettings
{
    [JsonPropertyName("python_executable")] public string PythonExecutable { get; set; } = "";
    [JsonPropertyName("script")] public string Script { get; set; } = """
        # input_table: rows from one connected workflow node (a list of dictionaries).
        # input_sources: table packages keyed by source node ID.
        # Assign output_table to send rows to the next workflow node.

        output_table = [
            {**record, "processed": True}
            for record in input_table
        ]
        """;
    [JsonPropertyName("required_system_variables")] public string RequiredSystemVariables { get; set; } = "";
    [JsonPropertyName("timeout_seconds")] public int TimeoutSeconds { get; set; } = 120;
}

public sealed class TypeScriptSettings : ConnectorSettings
{
    [JsonPropertyName("script")] public string Script { get; set; } = "output_table = input_table.map((record: any) => ({ ...record, processed: true }));";
    [JsonPropertyName("timeout_seconds")] public int TimeoutSeconds { get; set; } = 120;
}

public sealed class ReadDataSettings : ConnectorSettings
{
    [JsonPropertyName("input_path")] public string InputPath { get; set; } = "";
}

public sealed class RunPltSimSettings : ConnectorSettings
{
    [JsonPropertyName("python_executable")] public string PythonExecutable { get; set; } = "python";
    [JsonPropertyName("pltsim_version")] public string PltsimVersion { get; set; } = "25.4";
    [JsonPropertyName("model_path")] public string SimulationModelPath { get; set; } = "";
    [JsonPropertyName("pltsim_license")] public string PltsimLicense { get; set; } = "Professional";
    [JsonPropertyName("send_input_data")] public bool SendInputData { get; set; }
    [JsonPropertyName("pltsim_data_table_write")] public string PltsimDataTableWrite { get; set; } = ".Models.Model.DataTable";
    [JsonPropertyName("pltsim_input_tables")] public Dictionary<string, string> PltsimInputTables { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    [JsonPropertyName("custom_sim_start_mode")] public bool CustomSimStartMode { get; set; } = false;
    [JsonPropertyName("custom_sim_start_simtalk")] public string CustomSimStartSimtalk { get; set; } = "GAoptimization.resetGA\nGAOptimization.start";
    [JsonPropertyName("custom_sim_end_mode")] public bool CustomSimEndMode { get; set; }
    [JsonPropertyName("custom_sim_end_value_path")] public string CustomSimEndValuePath { get; set; } = "root.optimizationDone";
    [JsonPropertyName("pltsim_show_simulation")] public bool PltsimShowSimulation { get; set; }
    [JsonPropertyName("event_controller_path")] public string EventControllerPath { get; set; } = ".Models.Model.EventController";
    [JsonPropertyName("pltsim_data_table_return")] public string PltsimDataTableReturn { get; set; } = ".Models.Model.DataTable";
    [JsonPropertyName("simulation_timeout_seconds")] public int SimulationTimeoutSeconds { get; set; } = 120;
}
