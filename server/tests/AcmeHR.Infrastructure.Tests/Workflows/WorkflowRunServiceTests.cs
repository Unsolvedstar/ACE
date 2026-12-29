using AcmeHR.Application.Workflows;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Persistence;
using AcmeHR.Infrastructure.Workflows;
using Moq;

namespace AcmeHR.Infrastructure.Tests.Workflows;

public class WorkflowRunServiceTests
{
    private static Workflow AddWorkflow(ApplicationDbContext dbContext, Employee owner, bool isEnabled)
    {
        var workflow = new Workflow
        {
            Id = Guid.NewGuid(), Name = "Test Workflow", OwnerEmployeeId = owner.Id, GraphJson = """{"nodes":[],"edges":[]}""", IsEnabled = isEnabled,
        };
        dbContext.Workflows.Add(workflow);
        dbContext.SaveChanges();
        return workflow;
    }

    [Fact]
    public async Task Trigger_DisabledWorkflow_IsRefused()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.Employee);
        var workflow = AddWorkflow(dbContext, owner, isEnabled: false);
        var queue = new Mock<IWorkflowRunQueue>(MockBehavior.Strict);

        var result = await new WorkflowRunService(dbContext, queue.Object).TriggerAsync(workflow.Id, owner.Id);

        Assert.Equal("This workflow is disabled. Enable it to run it.", result.Error);
        Assert.Empty(dbContext.WorkflowRuns);
    }

    // If the browser hangs up right after the run was saved, it would stay "queued" for ever.
    [Fact]
    public async Task Trigger_OnceItIsSaved_IsQueuedNoMatterWhat()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.Employee);
        var workflow = AddWorkflow(dbContext, owner, isEnabled: true);
        var queue = new Mock<IWorkflowRunQueue>();
        using var request = new CancellationTokenSource();

        var result = await new WorkflowRunService(dbContext, queue.Object).TriggerAsync(workflow.Id, owner.Id, request.Token);

        Assert.True(result.Succeeded, result.Error);
        queue.Verify(q => q.EnqueueAsync(result.Value!.Id, CancellationToken.None), Times.Once);
    }
}
