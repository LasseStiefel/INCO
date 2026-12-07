namespace IncoConnector;

public static class ConnectorRegistry
{
    private static readonly IReadOnlyDictionary<string, IConnectorDefinition> Definitions = Discover();

    private static IReadOnlyDictionary<string, IConnectorDefinition> Discover()
    {
        var definitions = typeof(ConnectorRegistry).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(IConnectorDefinition).IsAssignableFrom(type))
            .Select(type => Activator.CreateInstance(type) as IConnectorDefinition
                ?? throw new InvalidOperationException($"Could not create connector definition '{type.FullName}'."))
            .OrderBy(definition => definition.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var duplicate = definitions.GroupBy(definition => definition.Type, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException($"Multiple connector definitions use type '{duplicate.Key}'.");
        return definitions.ToDictionary(definition => definition.Type, StringComparer.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<IConnectorDefinition> ListDefinitions() => Definitions.Values.ToList();
    public static IReadOnlyList<string> ListConnectors() => Definitions.Keys.ToList();
    public static IConnectorDefinition GetDefinition(string connectorType) => Definitions.TryGetValue(connectorType, out var definition)
        ? definition : throw new InvalidOperationException($"Unknown connector type '{connectorType}'.");
    public static ConnectorBase Build(ConnectorInstance config) => GetDefinition(config.ConnectorType).Create(config);
}
