using AcmeHR.Application.Workflows;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AcmeHR.Infrastructure.Workflows;

// Drains IWorkflowRunQueue and executes each run in its own DI scope, same shape as
// RefreshTokenCleanupService but consuming a Channel via await foreach instead of a PeriodicTimer.
// This keeps "Run now" non-blocking: the controller enqueues and returns immediately, this worker
// does the actual (potentially slow) graph walk off the request thread.
public class WorkflowExecutionWorker(
    IWorkflowRunQueue queue, IServiceScopeFactory scopeFactory, ILogger<WorkflowExecutionWorker> logger) : BackgroundService
{
    private readonly DateTime _startedAtUtc = DateTime.UtcNow;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await EndInterruptedRunsAsync(stoppingToken);

        await foreach (var runId in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var executor = scope.ServiceProvider.GetRequiredService<IWorkflowRunExecutor>();
                await executor.ExecuteAsync(runId, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // IWorkflowRunExecutor already catches and records failures against the run itself;
                // this is a last-resort net so a bug in that handling can't take down the worker
                // loop and leave every subsequent queued run stuck forever.
                logger.LogError(ex, "Workflow run {RunId} crashed the execution worker loop unexpectedly.", runId);
            }
        }
    }

    // The queue is only kept in memory. A run that was in it, or under way, when the server went down would
    // look as if it was still going on for ever. It isn't started again: some of its steps may have been done.
    private async Task EndInterruptedRunsAsync(CancellationToken cancellationToken)
    {
        const string message = "The server was restarted before this was finished.";

        try
        {
            using var scope = scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var interrupted = await dbContext.WorkflowRuns
                .Include(r => r.Steps)
                .Where(r => r.QueuedAtUtc < _startedAtUtc
                    && (r.Status == WorkflowRunStatus.Queued || r.Status == WorkflowRunStatus.Running))
                .ToListAsync(cancellationToken);

            foreach (var run in interrupted)
            {
                run.Status = WorkflowRunStatus.Failed;
                run.ErrorMessage = message;
                run.CompletedAtUtc = DateTime.UtcNow;

                foreach (var step in run.Steps.Where(s => s.Status == WorkflowStepStatus.Running))
                {
                    step.Status = WorkflowStepStatus.Failed;
                    step.ErrorMessage = message;
                    step.CompletedAtUtc = DateTime.UtcNow;
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Workflow runs that were interrupted by a restart could not be ended.");
        }
    }
}
