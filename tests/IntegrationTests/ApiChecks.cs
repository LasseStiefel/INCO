using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using SimBridge;

internal static class ApiChecks
{
    public static async Task Run()
    {
        const string variableName = "SIMBRIDGE_TEST_API_SECRET";
        var previousValue = Environment.GetEnvironmentVariable(variableName);
        Environment.SetEnvironmentVariable(variableName, null);
        try
        {
            SystemVariables.Write(new Dictionary<string, string> { [variableName] = "test-api-secret" });
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var requestTask = ReadRequestAndRespond(listener);
            var connector = new ApiConnector(new ConnectorInstance
            {
                Id = "api-test",
                Name = "API test",
                ConnectorType = "api",
                Settings = new ApiSettings
                {
                    Endpoint = $"http://127.0.0.1:{port}/",
                    Authentication = "bearer",
                    SecretEnvironmentVariable = variableName
                }
            });

            await connector.FetchDataAsync(CancellationToken.None);
            var request = await requestTask;
            Check(request.Contains("Authorization: Bearer test-api-secret", StringComparison.OrdinalIgnoreCase),
                "API connector resolves authentication secrets from workspace system variables");
        }
        finally
        {
            Environment.SetEnvironmentVariable(variableName, previousValue);
        }
        await SoapResponsePath();
    }

    private static async Task SoapResponsePath()
    {
        const string xml = """
            <soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/" xmlns:a="urn:orders" xmlns:b="urn:metadata">
              <soap:Body>
                <a:LookupResponse>
                  <b:Results><a:Row><a:Order>metadata</a:Order></a:Row></b:Results>
                  <a:Results><a:Row><a:Order>A1</a:Order></a:Row><a:Row><a:Order>B2</a:Order></a:Row></a:Results>
                </a:LookupResponse>
              </soap:Body>
            </soap:Envelope>
            """;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        async Task<JsonArray> Fetch(string[] path)
        {
            var response = ReadRequestAndRespond(listener, xml, "text/xml");
            var connector = new ApiConnector(new ConnectorInstance
            {
                ConnectorType = "api",
                Settings = new ApiSettings
                {
                    Endpoint = endpoint, Mode = "soap", SoapRequestTemplate = "<request/>", SoapResponsePath = path
                }
            });
            var result = await connector.FetchDataAsync(CancellationToken.None);
            await response;
            return result["table"]!.AsArray();
        }
        var records = await Fetch(["{urn:orders}LookupResponse", "{urn:orders}Results", "{urn:orders}Row"]);
        Check(records.Count == 2 && records[0]?["Order"]?.GetValue<string>() == "A1" &&
            records[1]?["Order"]?.GetValue<string>() == "B2", "SOAP response selection converts repeated elements in the configured namespace");
        var empty = await Fetch(["{urn:orders}LookupResponse", "{urn:orders}Results", "{urn:orders}Missing"]);
        Check(empty.Count == 0, "An absent SOAP response child returns no records instead of falling back to other elements");

        var rawResponse = ReadRequestAndRespond(listener, xml, "text/xml");
        var rawConnector = new ApiConnector(new ConnectorInstance
        {
            ConnectorType = "api",
            Settings = new ApiSettings
            {
                Endpoint = endpoint, Mode = "soap", SoapRequestTemplate = "<request/>",
                SoapResponsePath = ["{urn:orders}LookupResponse", "{urn:metadata}Results", "{urn:orders}Row"]
            }
        });
        var raw = await rawConnector.FetchPipelineInputAsync(new WorkflowData(), CancellationToken.None);
        await rawResponse;
        var preview = await ConnectorPipeline.EvaluateAsync("api", raw, new ConnectorPipelineSettings
        {
            Structure = new() { Path = "/0/LookupResponse/{urn:orders}Results/Row" },
        }, 1, CancellationToken.None, describe: true);
        Check(preview.Preview.Standard?.Rows[0]?["Order"]?.GetValue<string>() == "A1" &&
            preview.Preview.Paths.Contains("/0/LookupResponse/{urn:metadata}Results/Row"),
            $"SOAP configuration fetch preserves both response branches for the Standard tab. {preview.Preview.StageError}");
    }

    private static async Task<string> ReadRequestAndRespond(TcpListener listener, string content = "{\"table\":[]}", string contentType = "application/json")
    {
        using var client = await listener.AcceptTcpClientAsync();
        await using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var headers = new StringBuilder();
        string? line;
        while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
            headers.AppendLine(line);

        var body = Encoding.UTF8.GetBytes(content);
        var responseHeaders = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 200 OK\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(responseHeaders);
        await stream.WriteAsync(body);
        return headers.ToString();
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new Exception("FAILED API: " + message);
        Console.WriteLine("PASS API: " + message);
    }
}
