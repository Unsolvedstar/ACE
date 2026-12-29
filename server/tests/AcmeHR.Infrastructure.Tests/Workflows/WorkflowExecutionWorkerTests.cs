using AcmeHR.Application.Workflows;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Persistence;
using AcmeHR.Infrastructure.Workflows;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AcmeHR.Infrastructure.Tests.Workflows;

public sealed class WorkflowExecutionWorkerTests : IAsyncDisposable
{
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    private readonly Mock<IWorkflowRunExecutor> _executor = new();
    private readonly WorkflowRunQueue _queue = new();
    private readonly ServiceProvider _services;

    public WorkflowExecutionWorkerTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase(database))
            .AddSingleton(_executor.Object)
            .BuildServiceProvider();
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    private WorkflowExecutionWorker CreateWorker() => new(
        _queue, _services.GetRequiredService<IServiceScopeFactory>(), NullLogger<WorkflowExecutionWorker>.Instance);

    private ApplicationDbContext Open() => _services.CreateScope().ServiceProvider.GetRequiredService<ApplicationDbContext>();

    // The queue is only kept in memory, so nothing would ever happen to them any more.
    [Fact]
    public async Task RunsFromBeforeARestart_AreEndedInsteadOfGoingOnForEver()
    {
        Guid Add(ApplicationDbContext dbContext, WorkflowRunStatus status, DateTime queuedAtUtc, WorkflowStepStatus? step = null)
        {
            var run = new WorkflowRun { Id = Guid.NewGuid(), Status = status, QueuedAtUtc = queuedAtUtc };
            if (step is not null)
            {
                run.Steps.Add(new WorkflowRunStep { Id = Guid.NewGuid(), NodeId = "n", NodeType = "webhook", Status = step.Value });
            }

            dbContext.WorkflowRuns.Add(run);
            return run.Id;
        }

        var before = DateTime.UtcNow.AddMinutes(-1);
        Guid queued, running, done, queuedAfterTheStart;
        using (var dbContext = Open())
        {
            queued = Add(dbContext, WorkflowRunStatus.Queued, before);
            running = Add(dbContext, WorkflowRunStatus.Running, before, WorkflowStepStatus.Running);
            done = Add(dbContext, WorkflowRunStatus.Succeeded, before, WorkflowStepStatus.Succeeded);
            queuedAfterTheStart = Add(dbContext, WorkflowRunStatus.Queued, DateTime.UtcNow.AddMinutes(1));
            dbContext.SaveChanges();
        }

        // Once the worker gets to this one, it has dealt with the others.
        var isWorking = new TaskCompletionSource();
        _executor.Setup(e => e.ExecuteAsync(queuedAfterTheStart, It.IsAny<CancellationToken>()))
            .Returns(() => { isWorking.TrySetResult(); return Task.CompletedTask; });
        await _queue.EnqueueAsync(queuedAfterTheStart);
        using var worker = CreateWorker();
        await worker.StartAsync(default);
        await isWorking.Task.WaitAsync(MaxWait);
        await worker.StopAsync(default);

        using var afterwards = Open();
        var runs = await afterwards.WorkflowRuns.Include(r => r.Steps).ToDictionaryAsync(r => r.Id);
        foreach (var ended in new[] { runs[queued], runs[running] })
        {
            Assert.Equal(WorkflowRunStatus.Failed, ended.Status);
            Assert.Equal("The server was restarted before this was finished.", ended.ErrorMessage);
            Assert.NotNull(ended.CompletedAtUtc);
        }

        Assert.Equal(WorkflowStepStatus.Failed, Assert.Single(runs[running].Steps).Status);
        Assert.Equal(WorkflowRunStatus.Succeeded, runs[done].Status);
        Assert.Equal(WorkflowRunStatus.Queued, runs[queuedAfterTheStart].Status);
        _executor.Verify(e => e.ExecuteAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    // A call that was broken off throws the same kind of exception as a server that is shutting down.
    [Fact]
    public async Task RunThatIsBrokenOff_DoesNotKeepTheNextOnesFromRunning()
    {
        var (brokenOff, next) = (Guid.NewGuid(), Guid.NewGuid());
        var gotToTheNext = new TaskCompletionSource();
        _executor.Setup(e => e.ExecuteAsync(brokenOff, It.IsAny<CancellationToken>())).ThrowsAsync(new TaskCanceledException());
        _executor.Setup(e => e.ExecuteAsync(next, It.IsAny<CancellationToken>()))
            .Returns(() => { gotToTheNext.TrySetResult(); return Task.CompletedTask; });
        await _queue.EnqueueAsync(brokenOff);
        await _queue.EnqueueAsync(next);

        using var worker = CreateWorker();
        await worker.StartAsync(default);
        await gotToTheNext.Task.WaitAsync(MaxWait);
        await worker.StopAsync(default);
    }
}
