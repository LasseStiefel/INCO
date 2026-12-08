using System.Data.Common;
using System.Data.Odbc;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace SimBridge;

public sealed class SqlProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Local SQLite";
    public string Provider { get; set; } = "sqlite";
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5432;
    public string Database { get; set; } = "";
    public string Username { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Password { get; set; }
    public string PasswordEnvironmentVariable { get; set; } = "";
    public bool IntegratedSecurity { get; set; }
    public bool UseTls { get; set; } = true;
    public string FilePath { get; set; } = "";
}

public sealed class SqlSettings : ConnectorSettings
{
    [JsonPropertyName("profiles")] public List<SqlProfile> Profiles { get; set; } = new() { new SqlProfile { Id = "default" } };
    [JsonPropertyName("profile_id")] public string ProfileId { get; set; } = "default";
    [JsonPropertyName("operation_mode")] public string OperationMode { get; set; } = "read";
    [JsonPropertyName("query")] public string Query { get; set; } = "SELECT 1 AS example";
    [JsonPropertyName("timeout_seconds")] public int TimeoutSeconds { get; set; } = 30;
    [JsonPropertyName("maximum_rows")] public int MaximumRows { get; set; } = 10000;
}

public sealed class SqlConnector(ConnectorInstance config) : ConnectorBase<SqlSettings>(config)
{
    public override string TypeName => "sql";
    public override JsonObject FetchJson() => QueryAsync(CancellationToken.None).GetAwaiter().GetResult();
    public override Task<JsonObject> FetchDataAsync(CancellationToken token) => Task.Run(() => QueryAsync(token), token);
    public override async Task<JsonArray> FetchPipelineInputAsync(WorkflowData input, CancellationToken token) =>
        (await Task.Run(() => QueryAsync(token, nativeTypes: true), token))["table"]!.AsArray();

    public DbConnection CreateConnection()
    {
        var profile = Settings.Profiles.SingleOrDefault(p => p.Id == Settings.ProfileId)
            ?? throw new InvalidOperationException("Select an existing SQL connection profile.");
        if (Settings.TimeoutSeconds is < 1 or > 3600) throw new InvalidOperationException("SQL timeout must be 1–3600 seconds.");
        if (profile.Provider == "sqlite")
        {
            if (string.IsNullOrWhiteSpace(profile.FilePath)) throw new InvalidOperationException("Select an existing SQLite database file.");
            var file = AppPaths.Resolve(profile.FilePath);
            if (!File.Exists(file)) throw new FileNotFoundException("SQLite database file does not exist.", file);
            return new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, DefaultTimeout = Settings.TimeoutSeconds }.ToString());
        }
        if (profile.Provider is not ("postgresql" or "sqlserver")) throw new InvalidOperationException("Unsupported SQL provider.");
        if (string.IsNullOrWhiteSpace(profile.Host) || string.IsNullOrWhiteSpace(profile.Database) || profile.Port is < 1 or > 65535)
            throw new InvalidOperationException("SQL profile requires host, database, and a port between 1 and 65535.");
        var integrated = profile.Provider == "sqlserver" && profile.IntegratedSecurity;
        var password = "";
        if (!integrated)
        {
            if (string.IsNullOrWhiteSpace(profile.Username)) throw new InvalidOperationException("SQL username is required.");
            var variable = profile.PasswordEnvironmentVariable;
            password = !string.IsNullOrEmpty(profile.Password) ? profile.Password
                : string.IsNullOrWhiteSpace(variable) ? ""
                : SystemVariables.Resolve(variable) is { Length: > 0 } value ? value
                : throw new InvalidOperationException($"Set {variable} in Settings > System variables to connect to SQL.");
        }
        if (profile.Provider == "postgresql")
            return new NpgsqlConnection(new NpgsqlConnectionStringBuilder { Host = profile.Host, Port = profile.Port, Database = profile.Database,
                Username = profile.Username, Password = password, SslMode = profile.UseTls ? SslMode.VerifyFull : SslMode.Disable,
                Timeout = Settings.TimeoutSeconds, CommandTimeout = Settings.TimeoutSeconds }.ToString());
        var connectionString = new OdbcConnectionStringBuilder
        {
            Driver = "ODBC Driver 18 for SQL Server",
            ["Server"] = QuoteOdbcValue($"tcp:{profile.Host},{profile.Port}"),
            ["Database"] = QuoteOdbcValue(profile.Database),
            ["Encrypt"] = profile.UseTls ? "yes" : "no",
            ["TrustServerCertificate"] = "no"
        };
        if (integrated)
            connectionString["Trusted_Connection"] = "yes";
        else
        {
            connectionString["UID"] = QuoteOdbcValue(profile.Username);
            connectionString["PWD"] = QuoteOdbcValue(password);
        }
        return new OdbcConnection(connectionString.ConnectionString) { ConnectionTimeout = Settings.TimeoutSeconds };
    }

    // The builder treats already-braced text as ODBC syntax. Quote raw values explicitly.
    private static string QuoteOdbcValue(string value) => "{" + value.Replace("}", "}}") + "}";

    private async Task<JsonObject> QueryAsync(CancellationToken token, bool nativeTypes = false)
    {
        if (string.IsNullOrWhiteSpace(Settings.Query)) throw new InvalidOperationException("Enter a SQL query.");
        if (Settings.MaximumRows is < 1 or > 1000000) throw new InvalidOperationException("Maximum rows must be 1–1000000.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(Settings.TimeoutSeconds, 1, 3600)));
        var ct = deadline.Token;
        await using var connection = CreateConnection();
        try { await connection.OpenAsync(ct); }
        catch (OdbcException ex) when (ex.Errors.Cast<OdbcError>().Any(error => error.SQLState is "IM002" or "IM003"))
        {
            throw new InvalidOperationException("SQL Server requires Microsoft ODBC Driver 18 for SQL Server. Install the driver for this application's architecture and retry.", ex);
        }
        ct.ThrowIfCancellationRequested();
        await using var command = connection.CreateCommand();
        command.CommandText = Settings.Query;
        command.CommandTimeout = Settings.TimeoutSeconds;
        using var registration = ct.Register(() => { try { command.Cancel(); } catch { } });
        if (Settings.OperationMode == "write")
        {
            var affected = await command.ExecuteNonQueryAsync(ct);
            return new JsonObject { ["table"] = new JsonArray(new JsonObject { ["rows_affected"] = affected }) };
        }
        if (Settings.OperationMode != "read") throw new InvalidOperationException("Choose Read or Write mode.");
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (reader.FieldCount == 0) throw new InvalidOperationException("SQL query must return a result set.");
        var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        if (columns.Any(string.IsNullOrWhiteSpace) || columns.Distinct(StringComparer.OrdinalIgnoreCase).Count() != columns.Length)
            throw new InvalidOperationException("Query columns must have unique, non-empty names. Use SQL aliases.");
        var records = new JsonArray();
        while (await reader.ReadAsync(ct))
        {
            ct.ThrowIfCancellationRequested();
            if (records.Count >= Settings.MaximumRows) throw new InvalidOperationException("SQL result exceeds Maximum rows. Limit the query or increase the limit.");
            var row = new JsonObject();
            for (var i = 0; i < columns.Length; i++)
            {
                var value = reader.GetValue(i);
                row[columns[i]] = nativeTypes ? ConnectorPipeline.SourceValue(value) : value switch
                {
                    DBNull => null,
                    byte[] bytes => Convert.ToBase64String(bytes),
                    DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
                    DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
                    bool boolean => boolean ? "true" : "false",
                    _ => Convert.ToString(value, CultureInfo.InvariantCulture)
                };
            }
            records.Add(row);
        }
        if (await reader.NextResultAsync(ct)) throw new InvalidOperationException("Return one result set per SQL component.");
        var result = new JsonObject { ["table"] = records };
        return nativeTypes ? result : JsonStore.ValidateTable(result);
    }
}

public sealed class SqlConnectorDefinition : ConnectorDefinition<SqlSettings>
{
    public override bool AcceptsData => false;
    public override string Type => "sql";
    public override string DisplayName => "SQL Query";
    public override string EditorKind => "sql";
    public override string HelpText => "Run a SQL query using a saved connection profile. SQL Server requires Microsoft ODBC Driver 18 installed separately.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[] {
        new ConfigField("query", "SQL query", FieldKind.Multiline, true),
        new ConfigField("timeout_seconds", "Timeout (seconds)", FieldKind.Integer),
        new ConfigField("maximum_rows", "Maximum rows", FieldKind.Integer)
    };
    public override IReadOnlyList<FlowAction> Actions { get; } = new[] { new FlowAction("fetch_to_json", "Query table", DataBehavior: FlowDataBehavior.Source) };
    public override ConnectorBase Create(ConnectorInstance instance) => new SqlConnector(instance);
}
