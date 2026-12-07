using System.Text.Json.Nodes;
using IncoConnector;

internal static class ConnectorTestExtensions
{
    public static async Task<JsonObject> FetchToJsonAsync(this ConnectorBase connector, string destination, CancellationToken token)
    {
        var payload = await connector.FetchDataAsync(token);
        var saver = new SaveJsonConnector(new ConnectorInstance
        {
            Name = connector.Name,
            ConnectorType = "save_json",
            Settings = new SaveJsonSettings()
        });
        return await saver.SaveAsync(payload, new FlowStep { Action = "save_json", OutputPath = destination }, token);
    }
}
