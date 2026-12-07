using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace IncoConnector;

public sealed class ApiSettings : ConnectorSettings
{
    [JsonPropertyName("mode")] public string Mode { get; set; } = "rest";
    [JsonPropertyName("endpoint")] public string Endpoint { get; set; } = "";
    [JsonPropertyName("operation_mode")] public string? OperationMode { get; set; }
    [JsonPropertyName("method")] public string Method { get; set; } = "GET";
    [JsonPropertyName("authentication")] public string Authentication { get; set; } = "none";
    [JsonPropertyName("username")] public string Username { get; set; } = "";
    [JsonPropertyName("secret_environment_variable")] public string SecretEnvironmentVariable { get; set; } = "";
    [JsonPropertyName("api_key_header")] public string ApiKeyHeader { get; set; } = "X-API-Key";
    [JsonPropertyName("headers_json")] public string HeadersJson { get; set; } = "{}";
    [JsonPropertyName("query_parameters_json")] public string QueryParametersJson { get; set; } = "{}";
    [JsonPropertyName("body_mode")] public string BodyMode { get; set; } = "workflow";
    [JsonPropertyName("request_body")] public string RequestBody { get; set; } = "";
    [JsonPropertyName("response_path")] public string ResponsePath { get; set; } = "";
    [JsonPropertyName("timeout_seconds")] public int TimeoutSeconds { get; set; } = 30;
    [JsonPropertyName("wsdl_source")] public string WsdlSource { get; set; } = "";
    [JsonPropertyName("soap_version")] public string SoapVersion { get; set; } = "1.1";
    [JsonPropertyName("soap_action")] public string SoapAction { get; set; } = "";
    [JsonPropertyName("soap_operation")] public string SoapOperation { get; set; } = "";
    [JsonPropertyName("soap_namespace")] public string SoapNamespace { get; set; } = "";
    [JsonPropertyName("soap_request_template")] public string SoapRequestTemplate { get; set; } = "";
    [JsonPropertyName("soap_response_path")] public string[] SoapResponsePath { get; set; } = [];
    [JsonPropertyName("soap_response_shape")] public JsonArray SoapResponseShape { get; set; } = new();
}

public sealed class ApiConnector(ConnectorInstance config) : ConnectorBase<ApiSettings>(config)
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false });
    public override string TypeName => "api";
    public override JsonObject FetchJson() => FetchDataAsync(CancellationToken.None).GetAwaiter().GetResult();

    public override Task<JsonObject> FetchDataAsync(CancellationToken token) => SendAsync(null, null, token);

    private async Task<JsonObject> SendAsync(string? requestBody, string? soapTemplate, CancellationToken token, bool raw = false)
    {
        if (!Uri.TryCreate(Settings.Endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Enter a valid HTTP or HTTPS endpoint.");
        if (Settings.TimeoutSeconds is < 1 or > 3600) throw new InvalidOperationException("Timeout must be between 1 and 3600 seconds.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(Settings.TimeoutSeconds));
        var ct = deadline.Token;
        var soap = Settings.Mode.Equals("soap", StringComparison.OrdinalIgnoreCase);
        var method = soap ? HttpMethod.Post : new HttpMethod(Settings.Method.ToUpperInvariant());
        if (Settings.OperationMode is not (null or "read" or "write"))
            throw new InvalidOperationException("Choose Read or Write mode.");
        var safeMethod = method == HttpMethod.Get || method == HttpMethod.Head;
        if (!soap && (Settings.OperationMode == "read" && !safeMethod ||
                      Settings.OperationMode == "write" && safeMethod))
            throw new InvalidOperationException("The HTTP method does not match the connector operation mode.");
        var content = BuildBody(soap, ct, requestBody, soapTemplate);
        uri = AddQueryParameters(uri);
        using var request = new HttpRequestMessage(method, uri) { Content = content };
        ApplyHeaders(request, uri);
        if (soap && !string.IsNullOrWhiteSpace(Settings.SoapAction))
        {
            if (Settings.SoapVersion == "1.2" && request.Content is not null)
                request.Content.Headers.ContentType!.Parameters.Add(new System.Net.Http.Headers.NameValueHeaderValue("action", $"\"{Settings.SoapAction.Replace("\"", "", StringComparison.Ordinal)}\""));
            else request.Headers.TryAddWithoutValidation("SOAPAction", $"\"{Settings.SoapAction.Replace("\"", "", StringComparison.Ordinal)}\"");
        }
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is >= HttpStatusCode.MovedPermanently and <= HttpStatusCode.TemporaryRedirect)
            throw new InvalidOperationException("API endpoint redirected the request. Update the configured endpoint to the final HTTPS URL.");
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length > 16 * 1024 * 1024) throw new InvalidOperationException("API response exceeds the 16 MiB limit.");
        var text = Encoding.UTF8.GetString(bytes);
        if (!response.IsSuccessStatusCode)
        {
            var detail = soap ? TrySoapFault(text) : null;
            throw new InvalidOperationException(detail ?? $"API returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");
        }
        if (raw)
        {
            var payload = soap ? ToJson(ParseSoapBody(text), preserveNamespaces: true)
                : string.IsNullOrWhiteSpace(text) ? new JsonArray() : JsonNode.Parse(text);
            return new JsonObject { [ConnectorPipeline.InputKey(TypeName)] = ConnectorPipeline.InputRows(TypeName, payload) };
        }
        var result = soap ? ParseSoap(text) : ParseRest(text);
        return JsonStore.ValidateTable(result);
    }

    public override async Task<ComponentExecutionResult> ExecuteAsync(FlowStep step, string nodeId, WorkflowData input, CancellationToken token)
    {
        if (step.Action != "fetch_to_json") return await base.ExecuteAsync(step, nodeId, input, token);
        var (requestBody, soapTemplate) = ResolveWorkflowRequest(input);
        var output = await SendAsync(requestBody, soapTemplate, token);
        return new(WorkflowData.From(nodeId, output), $"Received {output["table"]!.AsArray().Count} API row(s).");
    }

    public override async Task<JsonArray> FetchPipelineInputAsync(WorkflowData input, CancellationToken token)
    {
        var (requestBody, soapTemplate) = ResolveWorkflowRequest(input);
        var output = await SendAsync(requestBody, soapTemplate, token, raw: true);
        return output[ConnectorPipeline.InputKey(TypeName)]!.AsArray();
    }

    private (string? Body, string? Template) ResolveWorkflowRequest(WorkflowData input)
    {
        var soap = Settings.Mode.Equals("soap", StringComparison.OrdinalIgnoreCase);
        string? requestBody = null;
        string? soapTemplate = null;
        if (!soap && Settings.BodyMode == "workflow" && Settings.Method.ToUpperInvariant() is not ("GET" or "HEAD"))
            requestBody = input.RequireSingle().ToJsonString();
        if (soap)
        {
            soapTemplate = Settings.SoapRequestTemplate;
            if (soapTemplate.Contains("{{records_xml}}", StringComparison.Ordinal))
                throw new InvalidOperationException("Update the SOAP request template to use {{table_xml}}.");
            if (soapTemplate.Contains("{{table_xml}}", StringComparison.Ordinal))
            {
                var rows = input.RequireSingle()["table"]!.AsArray();
                var xml = string.Concat(rows.Select(row => "<row>" + SecurityElementEscape(row!.ToJsonString()) + "</row>"));
                soapTemplate = soapTemplate.Replace("{{table_xml}}", xml, StringComparison.Ordinal);
            }
        }
        return (requestBody, soapTemplate);
    }

    private HttpContent? BuildBody(bool soap, CancellationToken token, string? requestBody = null, string? soapTemplate = null)
    {
        _ = token;
        if (soap)
        {
            var template = soapTemplate ?? Settings.SoapRequestTemplate;
            if (string.IsNullOrWhiteSpace(template)) throw new InvalidOperationException("Import a WSDL operation or enter a SOAP request template.");
            return new StringContent(template, Encoding.UTF8, Settings.SoapVersion == "1.2" ? "application/soap+xml" : "text/xml");
        }
        if (Settings.BodyMode == "none" || Settings.Method.ToUpperInvariant() is "GET" or "HEAD") return null;
        if (Settings.BodyMode == "workflow")
        {
            if (requestBody is null) throw new InvalidOperationException("Workflow request input is missing.");
            return new StringContent(requestBody, Encoding.UTF8, "application/json");
        }
        return new StringContent(Settings.RequestBody ?? "", Encoding.UTF8, "application/json");
    }

    private void ApplyHeaders(HttpRequestMessage request, Uri uri)
    {
        JsonObject headers;
        try { headers = JsonNode.Parse(Settings.HeadersJson)?.AsObject() ?? new JsonObject(); }
        catch { throw new InvalidOperationException("Headers must be a JSON object of name/value pairs."); }
        foreach (var pair in headers)
        {
            var name = pair.Key;
            var value = pair.Value?.GetValue<string>() ?? "";
            if (name.Equals("Host", StringComparison.OrdinalIgnoreCase) || name.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Host and Authorization headers are controlled by the connection settings.");
            if (!request.Headers.TryAddWithoutValidation(name, value))
                if (request.Content is null || !request.Content.Headers.TryAddWithoutValidation(name, value))
                    throw new InvalidOperationException($"Invalid API header '{name}'.");
        }
        if (Settings.Authentication == "none") return;
        var secretName = Settings.SecretEnvironmentVariable;
        var secret = string.IsNullOrWhiteSpace(secretName)
            ? null
            : SystemVariables.Resolve(secretName);
        if (string.IsNullOrEmpty(secret)) throw new InvalidOperationException("The configured API secret environment variable is missing or empty. Store its value in Settings > System Variables or configure it in the application environment.");
        if (Settings.Authentication == "bearer") request.Headers.Authorization = new("Bearer", secret);
        else if (Settings.Authentication == "basic") request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(Settings.Username + ":" + secret)));
        else if (Settings.Authentication == "api_key")
        {
            if (Settings.ApiKeyHeader.Equals("Host", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(Settings.ApiKeyHeader)) throw new InvalidOperationException("Specify a valid API key header.");
            request.Headers.TryAddWithoutValidation(Settings.ApiKeyHeader, secret);
        }
        else throw new InvalidOperationException("Select a supported authentication mode.");
        _ = uri;
    }

    private Uri AddQueryParameters(Uri uri)
    {
        JsonObject parameters;
        try { parameters = JsonNode.Parse(Settings.QueryParametersJson)?.AsObject() ?? new JsonObject(); }
        catch { throw new InvalidOperationException("Query parameters must be a JSON object of name/value pairs."); }
        if (parameters.Count == 0) return uri;
        var builder = new UriBuilder(uri);
        var values = System.Web.HttpUtility.ParseQueryString(builder.Query);
        foreach (var pair in parameters) values[pair.Key] = pair.Value?.GetValue<string>() ?? "";
        builder.Query = values.ToString();
        return builder.Uri;
    }

    private JsonObject ParseRest(string text)
    {
        JsonNode? root;
        if (string.IsNullOrWhiteSpace(text)) return new JsonObject { ["table"] = new JsonArray() };
        try { root = JsonNode.Parse(text); } catch { throw new InvalidOperationException("API response is not valid JSON."); }
        if (string.IsNullOrWhiteSpace(Settings.ResponsePath) && root is JsonObject { Count: 1 } table && table["table"] is JsonArray)
            return table;
        var node = root;
        foreach (var segment in Settings.ResponsePath.Split('.', StringSplitOptions.RemoveEmptyEntries))
            node = node is JsonObject obj && obj.TryGetPropertyValue(segment, out var next) ? next : null;
        if (node is null) throw new InvalidOperationException("Response path did not match the JSON response.");
        if (node is JsonArray array) return new JsonObject { ["table"] = array.DeepClone() };
        if (node is JsonObject record) return new JsonObject { ["table"] = new JsonArray(record.DeepClone()) };
        throw new InvalidOperationException("Response path must select a JSON object or array.");
    }

    private static XElement ParseSoapBody(string text)
    {
        XDocument doc;
        try { doc = XDocument.Parse(text, LoadOptions.None); } catch { throw new InvalidOperationException("SOAP response is not valid XML."); }
        var body = SoapBody(doc) ?? throw new InvalidOperationException("SOAP response has no Body element.");
        var fault = body.Element(body.Name.Namespace + "Fault");
        if (fault is not null) throw new InvalidOperationException("SOAP fault: " + string.Join("; ", fault.Descendants().Where(e => e.HasElements == false).Select(e => e.Value).Where(v => !string.IsNullOrWhiteSpace(v))));
        return body;
    }

    private JsonObject ParseSoap(string text)
    {
        var body = ParseSoapBody(text);
        if (Settings.SoapResponsePath is { Length: > 0 } path)
        {
            IEnumerable<XElement> matches = new[] { body };
            for (var index = 0; index < path.Length; index++)
            {
                var name = XName.Get(path[index]);
                matches = matches.SelectMany(element => element.Elements(name)).ToArray();
                if (index == 0 && !matches.Any())
                    throw new InvalidOperationException($"SOAP Body does not contain the configured response element '{name.LocalName}'.");
            }
            return new JsonObject { ["table"] = new JsonArray(matches.Select(element => ToJson(element)).ToArray()) };
        }
        var response = body.Elements().FirstOrDefault();
        if (response is null) return new JsonObject { ["table"] = new JsonArray() };
        var repeating = response.Elements().FirstOrDefault(child => child.HasElements);
        var items = repeating is null ? new[] { response } : response.Elements(repeating.Name).ToArray();
        return new JsonObject { ["table"] = new JsonArray(items.Select(element => ToJson(element)).ToArray()) };
    }

    private static JsonObject ToJson(XElement element, bool preserveNamespaces = false)
    {
        var result = new JsonObject();
        var children = element.Elements().ToArray();
        var collisions = preserveNamespaces
            ? children.GroupBy(child => child.Name.LocalName).Where(group => group.Select(child => child.Name).Distinct().Skip(1).Any()).Select(group => group.Key).ToHashSet()
            : new HashSet<string>();
        foreach (var group in children.GroupBy(child => collisions.Contains(child.Name.LocalName) ? child.Name.ToString() : child.Name.LocalName))
        {
            var values = group.Select(child => child.HasElements ? (JsonNode)ToJson(child, preserveNamespaces) : JsonValue.Create(child.Value)!).ToArray();
            result[group.Key] = values.Length == 1 ? values[0] : new JsonArray(values);
        }
        if (result.Count == 0) result["value"] = element.Value;
        return result;
    }

    private static string? TrySoapFault(string text)
    {
        try
        {
            var body = SoapBody(XDocument.Parse(text));
            var fault = body?.Element(body.Name.Namespace + "Fault");
            return fault is null ? null : "SOAP fault: " + string.Join("; ", fault.Descendants().Where(e => !e.HasElements).Select(e => e.Value));
        }
        catch { return null; }
    }

    private static XElement? SoapBody(XDocument document)
    {
        var envelope = document.Root;
        return envelope?.Name.LocalName == "Envelope" ? envelope.Element(envelope.Name.Namespace + "Body") : null;
    }
    private static string SecurityElementEscape(string value) => System.Security.SecurityElement.Escape(value) ?? "";
}

public sealed class ApiConnectorDefinition : ConnectorDefinition<ApiSettings>
{
    public override string Type => "api";
    public override string DisplayName => "API";
    public override string EditorKind => "api";
    public override string HelpText => "Call REST or SOAP services. Import a WSDL to discover SOAP operations and generate an editable request template.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[] {
        new ConfigField("endpoint", "Endpoint URL", FieldKind.Text, true),
        new ConfigField("method", "HTTP method", FieldKind.Text),
        new ConfigField("response_path", "REST response path", FieldKind.Text),
        new ConfigField("timeout_seconds", "Timeout (seconds)", FieldKind.Integer),
    };
    public override ConnectorBase Create(ConnectorInstance instance) => new ApiConnector(instance);
}
