using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SimBridge.Application;

public sealed record ConnectorSample(string Source, DateTimeOffset CapturedAt, JsonArray Rows);
public sealed record ConnectorSampleInfo(string Source, DateTimeOffset CapturedAt, int Count);

public sealed class ConnectorSamples
{
    private readonly object gate = new();
    private static string DirectoryPath => Path.Combine(AppPaths.BaseDirectory, ".simbridge-connector-samples");
    private readonly Dictionary<string, ConnectorSampleInfo?> metadata = new();

    public ConnectorSample? Get(string id)
    {
        lock (gate)
        {
            var path = PathFor(id);
            return File.Exists(path) ? JsonSerializer.Deserialize<ConnectorSample>(File.ReadAllText(path), AppPaths.SerializerOptions) : null;
        }
    }

    public ConnectorSampleInfo? Info(string id)
    {
        lock (gate)
        {
            if (metadata.TryGetValue(PathFor(id), out var info)) return info;
            var sample = Get(id);
            info = sample is null ? null : new(sample.Source, sample.CapturedAt, sample.Rows.Count);
            metadata[PathFor(id)] = info;
            return info;
        }
    }

    public ConnectorSampleInfo Save(string id, string source, JsonArray rows)
    {
        var sample = new ConnectorSample(source, DateTimeOffset.UtcNow, rows);
        var content = JsonSerializer.Serialize(sample);
        if (Encoding.UTF8.GetByteCount(content) > 24 * 1024 * 1024)
            throw new InvalidOperationException("The saved sample exceeds 24 MB. Choose a smaller sample.");
        lock (gate)
        {
            Directory.CreateDirectory(DirectoryPath);
            var path = PathFor(id);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, content);
                File.Move(temporary, path, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            return metadata[path] = new(sample.Source, sample.CapturedAt, rows.Count);
        }
    }

    private string PathFor(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 256)
            throw new InvalidOperationException("The connector ID is invalid.");
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)));
        return Path.Combine(DirectoryPath, name + ".json");
    }
}
