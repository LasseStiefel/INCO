using System.Text;
using System.Text.RegularExpressions;

namespace IncoConnector;

public static class SystemVariables
{
    private static readonly object Gate = new();
    private static readonly Regex NamePattern = new(@"^[A-Za-z_][A-Za-z0-9_]*$");

    public static Dictionary<string, string> Read() => Read(AppPaths.UserDirectory);

    private static Dictionary<string, string> Read(string workspace)
    {
        var path = Path.Combine(workspace, ".env");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(path)) return values;
        foreach (var line in File.ReadAllLines(path))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            var separator = trimmed.IndexOf('=');
            if (separator < 1) continue;
            var name = trimmed[..separator].Trim();
            if (!NamePattern.IsMatch(name)) continue;
            var value = trimmed[(separator + 1)..].Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
                value = System.Text.Json.JsonSerializer.Deserialize<string>(value) ?? "";
            values[name] = value;
        }
        return values;
    }

    public static string? Resolve(string name) =>
        Read().GetValueOrDefault(name) ?? Environment.GetEnvironmentVariable(name);

    public static void Update(Action<IDictionary<string, string>> change, string? workspace = null)
    {
        lock (Gate)
        {
            var directory = workspace ?? AppPaths.UserDirectory;
            var values = Read(directory);
            change(values);
            Write(values, directory);
        }
    }

    public static void Write(IReadOnlyDictionary<string, string> values) => Write(values, AppPaths.UserDirectory);

    private static void Write(IReadOnlyDictionary<string, string> values, string workspace)
    {
        if (values.Count > 200) throw new InvalidDataException("Too many system variables.");
        var content = new StringBuilder();
        foreach (var (name, value) in values.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            if (!NamePattern.IsMatch(name)) throw new InvalidDataException($"Invalid variable name: {name}");
            if (value.Length > 10000) throw new InvalidDataException($"Variable {name} is too long.");
            content.Append(name).Append('=').Append(System.Text.Json.JsonSerializer.Serialize(value)).AppendLine();
        }
        var path = Path.Combine(workspace, ".env");
        Directory.CreateDirectory(workspace);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content.ToString(), new UTF8Encoding(false));
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }
}
