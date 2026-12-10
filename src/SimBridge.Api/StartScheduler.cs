using SimBridge.Application;

namespace SimBridge.Api;

public sealed class StartScheduler(WorkflowRepository repository, RunCoordinator runs, StartSchedule schedule, SemaphoreSlim operations) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (!operations.Wait(0)) continue;
            try
            {
                lock (runs)
                {
                    using var project = AppPaths.UseProject(repository.ProjectFolder);
                    var document = repository.Get();
                    // JSON workflows, invalid drafts, and untrusted projects disarm recurring starts.
                    if (repository.IsJsonWorkflow || repository.TrustState != "trusted" || repository.Validate(document).Count > 0)
                        document = new WorkflowDocument();
                    schedule.Tick(document, DateTimeOffset.UtcNow, runs.IsRunning,
                        nodeId => runs.Start(document, nodeId,
                            (_, config) => repository.CaptureDataCheckerSchemaProposals(repository.Get().Revision, config),
                            recurring: true, onRecurringFailure: () =>
                            {
                                if (repository.DisableRecurringStartAfterFailure(nodeId))
                                    runs.Log($"Recurring Start '{nodeId}' was disabled after a run failed.");
                            }), runs.Log);
                }
            }
            finally { operations.Release(); }
        }
    }
}
