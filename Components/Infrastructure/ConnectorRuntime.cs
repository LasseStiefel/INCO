namespace IncoConnector;

public sealed class ConnectorRuntime
{
    public sealed record Breakpoint(string Id, string Name);
    private readonly Dictionary<string, (Breakpoint Info, TaskCompletionSource Completion)> breakpoints = new();
    public Breakpoint[] Breakpoints { get { lock (gate) return breakpoints.Values.Select(value => value.Info).ToArray(); } }
    public async Task WaitForResumeAsync(string name, CancellationToken token)
    {
        var id = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) breakpoints.Add(id, (new Breakpoint(id, name), completion));
        try { await completion.Task.WaitAsync(token); token.ThrowIfCancellationRequested(); }
        finally { lock (gate) breakpoints.Remove(id); }
    }
    public void Resume(string id)
    {
        lock (gate)
        {
            if (!breakpoints.TryGetValue(id, out var pending) || !pending.Completion.TrySetResult())
                throw new InvalidOperationException("This breakpoint is no longer waiting.");
        }
    }
    private readonly object gate = new();
    public event Action<string>? MessageLogged;
    public Action<ConnectorInstance>? SchemaProposalSink { get; set; }
    public void Log(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        Console.WriteLine(line);
        MessageLogged?.Invoke(line);
    }

    public ConnectorBase Resolve(ConnectorInstance instance)
    {
        var connector = ConnectorRegistry.Build(instance);
        connector.AttachLogger(Log);
        if (connector is DataCheckerComponent checker) checker.SchemaProposalSink = proposal => SchemaProposalSink?.Invoke(proposal);
        return connector;
    }
}
