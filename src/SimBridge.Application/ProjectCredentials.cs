using System.Text.Json.Nodes;

namespace SimBridge.Application;

internal static class ProjectCredentials
{
    internal static void StoreLocally(WorkflowDocument workflow, string workspace)
    {
        var secrets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var component in workflow.Components)
        {
            if (component.Type.Equals("api", StringComparison.OrdinalIgnoreCase))
                Move(component.Settings, "secret_value", "secret_environment_variable", "API");
            if (component.Type.Equals("sql", StringComparison.OrdinalIgnoreCase))
                foreach (var profile in SqlProfiles(component))
                    Move(profile, "Password", "PasswordEnvironmentVariable", "SQL");
        }
        if (secrets.Count > 0)
            SystemVariables.Update(values =>
            {
                foreach (var (name, value) in secrets) values.Add(name, value);
            }, workspace);

        void Move(JsonObject settings, string valueKey, string referenceKey, string kind)
        {
            string? secret = null;
            foreach (var key in Keys(settings, valueKey))
            {
                if (settings[key] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0)
                    secret = text;
                settings.Remove(key);
            }
            if (secret is null) return;
            foreach (var key in Keys(settings, referenceKey)) settings.Remove(key);
            var reference = $"SIMBRIDGE_{kind}_{Guid.NewGuid():N}";
            secrets.Add(reference, secret);
            settings[referenceKey] = reference;
        }
    }

    internal static IEnumerable<JsonObject> SqlProfiles(ComponentInstance component) =>
        Keys(component.Settings, "profiles").SelectMany(key =>
            component.Settings[key] is JsonArray profiles ? profiles.OfType<JsonObject>() : []);

    private static string[] Keys(JsonObject settings, string name) =>
        settings.Select(pair => pair.Key).Where(key => key.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
}
