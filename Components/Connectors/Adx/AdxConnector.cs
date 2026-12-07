using System.Text.Json.Nodes;
using Kusto.Data;
using Kusto.Data.Common;
using Kusto.Data.Net.Client;

namespace IncoConnector;

public sealed class AdxConnector(ConnectorInstance config) : ConnectorBase<AdxSettings>(config)
{
    public override string TypeName => "adx";
    public override TimeSpan OperationTimeout => TimeSpan.FromSeconds(Math.Max(1, Settings.QueryTimeoutSeconds));

    public override JsonObject FetchJson() => new() { ["table"] = ReadRows(false, CancellationToken.None) };

    public override async Task<JsonArray> FetchPipelineInputAsync(WorkflowData input, CancellationToken token) =>
        await Task.Run(() => ReadRows(true, token), token).WaitAsync(OperationTimeout, token);

    private JsonArray ReadRows(bool nativeTypes, CancellationToken token)
    {
        var clusterUrl = Settings.ClusterUrl;
        var databaseName = Settings.DatabaseName;
        var query = Settings.Query;
        if (string.IsNullOrWhiteSpace(clusterUrl) || string.IsNullOrWhiteSpace(databaseName) || string.IsNullOrWhiteSpace(query))
            throw new InvalidOperationException("ADX connector is not configured. Set the cluster URL, database, and query before running the call.");

        try
        {
            var kcsb = new KustoConnectionStringBuilder(clusterUrl)
            {
                InitialCatalog = databaseName,
                FederatedSecurity = true
            }.WithAadAzCliAuthentication();
            using var client = KustoClientFactory.CreateCslQueryProvider(kcsb);
            using var reader = client.ExecuteQuery(databaseName, query, new ClientRequestProperties());
            var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
            if (columns.Any(string.IsNullOrWhiteSpace) || columns.Distinct(StringComparer.OrdinalIgnoreCase).Count() != columns.Length)
                throw new InvalidOperationException("Query columns must have unique, non-empty names. Use query aliases.");
            var records = new JsonArray();
            while (reader.Read())
            {
                token.ThrowIfCancellationRequested();
                var row = new JsonObject();
                for (var index = 0; index < reader.FieldCount; index++)
                {
                    var value = reader.GetValue(index);
                    row[columns[index]] = nativeTypes ? ConnectorPipeline.SourceValue(value)
                        : value is null || value is DBNull ? null : JsonValue.Create(value.ToString());
                }
                records.Add(row);
            }
            return records;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException($"ADX fetch failed: {ex.Message}", ex);
        }
    }
}

public sealed class AdxConnectorDefinition : ConnectorDefinition<AdxSettings>
{
    public override bool AcceptsData => false;
    public override string Type => "adx";
    public override string DisplayName => "Azure Data Explorer";
    public override string HelpText => "Authentication uses Azure CLI. Run az login before fetching ADX data.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[]
    {
        new ConfigField("cluster_url", "Cluster URL", FieldKind.Text, true, Placeholder: "https://<cluster>.kusto.windows.net"),
        new ConfigField("database_name", "Database", FieldKind.Text, true),
        new ConfigField("query", "KQL query", FieldKind.Multiline, true),
        new ConfigField("query_timeout_seconds", "Query timeout (seconds)", FieldKind.Integer)
    };
    public override ConnectorBase Create(ConnectorInstance instance) => new AdxConnector(instance);
}
