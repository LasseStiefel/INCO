using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.Core;
using Azure.Identity;

namespace SimBridge;

public sealed class AdxConnector(ConnectorInstance config) : ConnectorBase<AdxSettings>(config)
{
    private static readonly AzureCliCredential Credential = new();
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public override string TypeName => "adx";
    public override TimeSpan OperationTimeout => TimeSpan.FromSeconds(Math.Max(1, Settings.QueryTimeoutSeconds));

    public override JsonObject FetchJson() => FetchDataAsync(CancellationToken.None).GetAwaiter().GetResult();

    public override async Task<JsonObject> FetchDataAsync(CancellationToken token) =>
        JsonStore.ValidateTable(new JsonObject { ["table"] = await QueryAsync(false, token) });

    public override Task<JsonArray> FetchPipelineInputAsync(WorkflowData input, CancellationToken token) =>
        QueryAsync(true, token);

    private async Task<JsonArray> QueryAsync(bool nativeTypes, CancellationToken token)
    {
        var databaseName = Settings.DatabaseName;
        var query = Settings.Query;
        if (string.IsNullOrWhiteSpace(Settings.ClusterUrl) || string.IsNullOrWhiteSpace(databaseName) || string.IsNullOrWhiteSpace(query))
            throw new InvalidOperationException("ADX connector is not configured. Set the cluster URL, database, and query before running the call.");

        if (!Uri.TryCreate(Settings.ClusterUrl, UriKind.Absolute, out var cluster) ||
            cluster.Scheme != Uri.UriSchemeHttps || !cluster.IsDefaultPort || cluster.UserInfo.Length != 0 ||
            cluster.AbsolutePath != "/" || cluster.Query.Length != 0 || cluster.Fragment.Length != 0 ||
            !cluster.IdnHost.EndsWith(".kusto.windows.net", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Enter the HTTPS cluster URL for public Azure, such as https://<cluster>.kusto.windows.net.");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(OperationTimeout);
        var ct = deadline.Token;
        try
        {
            var access = await Credential.GetTokenAsync(new TokenRequestContext(["https://api.kusto.windows.net/.default"]), ct);
            var requestId = $"SimBridge.Query;{Guid.NewGuid():D}";
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(cluster, "/v2/rest/query"))
            {
                Content = JsonContent.Create(new
                {
                    db = databaseName,
                    csl = query,
                    properties = JsonSerializer.Serialize(new
                    {
                        Options = new { results_progressive_enabled = false, servertimeout = OperationTimeout.ToString("c", CultureInfo.InvariantCulture) },
                        ClientRequestId = requestId
                    })
                })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access.Token);
            request.Headers.Add("x-ms-client-request-id", requestId);
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Azure returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}). Request ID: {requestId}");

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            return ReadRows(document.RootElement, nativeTypes, ct);
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException($"ADX query exceeded the {OperationTimeout.TotalSeconds:g}-second timeout.", ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException($"ADX fetch failed: {ex.Message}", ex);
        }
    }

    internal static JsonArray ReadRows(JsonElement frames, bool nativeTypes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (frames.ValueKind != JsonValueKind.Array || frames.GetArrayLength() == 0)
            throw new InvalidOperationException("Azure returned an invalid query response.");
        var completion = frames[frames.GetArrayLength() - 1];
        if (completion.GetProperty("FrameType").GetString() != "DataSetCompletion")
            throw new InvalidOperationException("Azure returned an incomplete query response.");
        if (completion.GetProperty("HasErrors").GetBoolean() || completion.GetProperty("Cancelled").GetBoolean())
            throw new InvalidOperationException("Azure reported that the query failed or was canceled. Partial rows were discarded.");

        foreach (var frame in frames.EnumerateArray())
        {
            if (frame.GetProperty("FrameType").GetString() != "DataTable" ||
                frame.GetProperty("TableKind").GetString() != "PrimaryResult")
                continue;

            var columns = frame.GetProperty("Columns").EnumerateArray().Select(column =>
                column.GetProperty("ColumnName").GetString() ?? "").ToArray();
            if (columns.Any(string.IsNullOrWhiteSpace) || columns.Distinct(StringComparer.OrdinalIgnoreCase).Count() != columns.Length)
                throw new InvalidOperationException("Query columns must have unique, non-empty names. Use query aliases.");

            var records = new JsonArray();
            foreach (var values in frame.GetProperty("Rows").EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                if (values.GetArrayLength() != columns.Length)
                    throw new InvalidOperationException("Azure returned a row that does not match the query columns.");
                var row = new JsonObject();
                for (var index = 0; index < columns.Length; index++)
                {
                    var value = values[index];
                    row[columns[index]] = value.ValueKind switch
                    {
                        JsonValueKind.Null => null,
                        JsonValueKind.String => JsonValue.Create(value.GetString()),
                        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False when nativeTypes =>
                            ConnectorPipeline.SourceValue(value),
                        JsonValueKind.True or JsonValueKind.False => JsonValue.Create(value.GetBoolean().ToString()),
                        _ => JsonValue.Create(value.GetRawText())
                    };
                }
                records.Add(row);
            }
            return records;
        }
        throw new InvalidOperationException("The Azure query returned no primary result table.");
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
