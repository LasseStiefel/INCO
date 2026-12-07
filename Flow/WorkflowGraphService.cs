
namespace IncoConnector;

public sealed class WorkflowGraphService
{
    public ConnectorFlow Compile(WorkflowGraph graph, ConnectorConfigFile config, string name, bool requireStart = false)
    {
        foreach (var node in graph.Nodes)
            if (config.Connectors.All(connector => connector.Id != node.ConnectorId))
                throw new InvalidOperationException("A workflow block references a connector that no longer exists.");
        var enabledConnectorIds = config.Connectors.Where(connector => connector.Enabled)
            .Select(connector => connector.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var workflowNodes = graph.Nodes.Where(node => enabledConnectorIds.Contains(node.ConnectorId)).ToList();
        if (workflowNodes.Count == 0) return new ConnectorFlow { Name = name };
        var nodeIds = workflowNodes.Select(node => node.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var connections = graph.Connections.Where(connection => nodeIds.Contains(connection.SourceNodeId) && nodeIds.Contains(connection.TargetNodeId)).ToList();
        if (connections.Any(connection => connection.SourceNodeId.Equals(connection.TargetNodeId, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("A connector cannot connect to itself.");

        var incoming = workflowNodes.ToDictionary(node => node.Id, _ => 0, StringComparer.OrdinalIgnoreCase);
        var outgoing = workflowNodes.ToDictionary(node => node.Id, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var connection in connections.DistinctBy(item => (item.SourceNodeId, item.TargetNodeId)))
        {
            incoming[connection.TargetNodeId]++;
            outgoing[connection.SourceNodeId].Add(connection.TargetNodeId);
        }
        var roots = workflowNodes.Where(node => incoming[node.Id] == 0).ToList();
        var starts = workflowNodes.Where(n => config.Connectors.Any(c => c.Id == n.ConnectorId && c.ConnectorType == "start")).ToList();
        foreach (var start in starts)
        {
            if (incoming[start.Id] != 0) throw new InvalidOperationException("Start nodes cannot have incoming connections.");
            if (!start.Actions.Any(a => a.Action == "start_flow" && a.Enabled)) throw new InvalidOperationException("Enable the Start flow action on each Start node.");
            var settings = (StartSettings)config.Connectors.Single(c => c.Id == start.ConnectorId).Settings;
            if (settings.IntervalMinutes is < 1 or > 525600) throw new InvalidOperationException("Start interval must be between 1 and 525600 minutes.");
        }
        if ((requireStart || starts.Count > 0) && (starts.Count == 0 || roots.Any(n => !starts.Contains(n))))
            throw new InvalidOperationException("Every flow must begin with a Start node. Connect all enabled nodes to a Start node.");
        if (!requireStart && starts.Count == 0 && roots.Count != 1)
            throw new InvalidOperationException("Connect every connector block into one workflow. The workflow must have exactly one starting connector.");

        var ordered = new List<WorkflowNode>();
        var ready = new Queue<WorkflowNode>(roots);
        var remainingIncoming = incoming.ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);
        while (ready.Count > 0)
        {
            var current = ready.Dequeue();
            ordered.Add(current);
            foreach (var target in outgoing[current.Id])
            {
                remainingIncoming[target]--;
                if (remainingIncoming[target] == 0)
                    ready.Enqueue(workflowNodes.Single(node => node.Id.Equals(target, StringComparison.OrdinalIgnoreCase)));
            }
        }
        if (ordered.Count != workflowNodes.Count) throw new InvalidOperationException("The workflow contains a cycle or disconnected connector blocks.");

        var flow = new ConnectorFlow { Name = name };
        foreach (var node in ordered)
        {
            var connector = config.Connectors.SingleOrDefault(item => item.Id == node.ConnectorId)
                ?? throw new InvalidOperationException("A workflow block references a connector that no longer exists.");
            var definition = ConnectorRegistry.GetDefinition(connector.ConnectorType);
            if (connector.Settings is GateSettings gate)
            {
                var branch = connector.ConnectorType == "branch";
                GateConnector.ValidateSettings(gate, branch);
                var action = branch ? "branch_check" : "gate_check";
                if (!node.Actions.Any(a => a.Action == action && a.Enabled))
                    throw new InvalidOperationException(branch ? "Enable Evaluate branch on each Branch node before running." : "Enable Check gate on each Gate node before running.");
            }
            if (connector.Settings is RunExternalProgramSettings program &&
                string.IsNullOrWhiteSpace(program.ResponseFilePath) &&
                node.Actions.Any(action => action.Enabled && action.Action == "wait_for_response"))
                throw new InvalidOperationException($"{connector.Name}: {RunExternalProgramConnector.ResponseFileRequired}");

            var executionNode = new FlowExecutionNode
            {
                NodeId = node.Id,
                ConnectorId = connector.Id,
                Dependencies = connections.Where(connection => connection.TargetNodeId.Equals(node.Id, StringComparison.OrdinalIgnoreCase))
                    .GroupBy(connection => connection.SourceNodeId, StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.First()).Select(connection => new FlowDependency
                    {
                        SourceNodeId = connection.SourceNodeId,
                        Condition = string.IsNullOrWhiteSpace(connection.Condition) ? "always" : connection.Condition.Trim().ToLowerInvariant(),
                        Field = connection.Field,
                        Value = connection.Value
                    }).ToList()
            };
            foreach (var capability in definition.Actions)
            {
                var action = node.Actions.FirstOrDefault(item => item.Action == capability.Key);
                if (action?.Enabled != true) continue;
                var step = new FlowStep
                {
                    Name = $"{capability.Label} - {connector.Name}", ConnectorId = connector.Id,
                    ConnectorType = connector.ConnectorType, Action = capability.Key,
                    OutputPath = action.OutputPath, OutputMode = action.OutputMode, DataBehavior = capability.DataBehavior
                };
                executionNode.Steps.Add(step);
            }
            flow.ExecutionNodes.Add(executionNode);
        }
        var supportedConditions = new HashSet<string>(new[] { "always", "has_records", "no_records", "field_equals", "field_not_equals", "branch_true", "branch_false" }, StringComparer.OrdinalIgnoreCase);
        foreach (var node in flow.ExecutionNodes)
            foreach (var dependency in node.Dependencies)
            {
                var source = flow.ExecutionNodes.Single(item => item.NodeId.Equals(dependency.SourceNodeId, StringComparison.OrdinalIgnoreCase));
                if (source.Steps.Any(step => step.Action == "branch_check") != (dependency.Condition is "branch_true" or "branch_false"))
                    throw new InvalidOperationException("Use the True or False output when connecting from a Branch node.");
                if (!supportedConditions.Contains(dependency.Condition))
                    throw new InvalidOperationException($"Unsupported connection condition '{dependency.Condition}'.");
                if ((dependency.Condition is "field_equals" or "field_not_equals") && string.IsNullOrWhiteSpace(dependency.Field))
                    throw new InvalidOperationException("Column-based connection conditions require a column name.");

            }
        return flow;
    }

}
