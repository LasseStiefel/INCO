namespace IncoConnector;

public sealed class BranchConnectorDefinition : ConnectorDefinition<GateSettings>
{
    public override string Type => "branch";
    public override string DisplayName => "Branch";
    public override ComponentCategory Category => ComponentCategory.System;
    public override string EditorKind => "gate";
    public override string HelpText => "Evaluate conditions once and pass incoming records through the True or False output.";
    public override IReadOnlyList<ConfigField> Fields { get; } = new[] { new ConfigField("conditions", "Conditions", FieldKind.Multiline) };
    public override IReadOnlyList<FlowAction> Actions { get; } = new[] { new FlowAction("branch_check", "Evaluate branch") };
    public override ConnectorBase Create(ConnectorInstance instance) => new GateConnector(instance);
}
