using AcmeHR.Application.Agents;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Tests.Agents;

// What a language model proposes can be incomplete, made up, or in another format than it was asked for.
public class AgentToolDispatcherTests
{
    private const string Unclear = "The assistant wasn't clear about what to do. Please try to ask for it in other words.";

    private static Task<AgentActionAudit> ProposeAsync(
        BoardWithAssistant board, string toolName, string argumentsJson, bool atOnce = false, Employee? requestedBy = null) =>
        board.Dispatcher.CreateProposalAsync(
            board.Board.Id, null, (requestedBy ?? board.Owner).Id, new AiToolCall(toolName, board.WithIds(argumentsJson)),
            atOnce, CancellationToken.None);

    [Theory]
    [InlineData("DeleteBoard", "{}", "The assistant proposed an action this system doesn't support.")]
    [InlineData("17", "{}", "The assistant proposed an action this system doesn't support.")]
    [InlineData("CreateTask", "{}", "The assistant didn't say what the new task is called.")]
    [InlineData("CreateTask", """{"title":" "}""", "The assistant didn't say what the new task is called.")]
    [InlineData("CreateTask", """{"title":"Order gloves","assigneeEmployeeId":"5f0c2a52-6f0e-4d39-8f5c-0d4f4f3f9f11"}""", "The assistant didn't name anyone who is a member of this board.")]
    [InlineData("CreateTask", """{"title":"Order gloves","assigneeEmployeeId":"Thabo"}""", Unclear)]
    [InlineData("CreateTask", """{"title":"Order gloves","dueDate":"next Friday"}""", Unclear)]
    [InlineData("CreateTask", "[]", Unclear)]
    [InlineData("CreateTask", "null", Unclear)]
    [InlineData("UpdateTaskStatus", """{"taskId":"TASK"}""", "The assistant didn't say where to move the task.")]
    [InlineData("UpdateTaskStatus", """{"taskId":"TASK","status":7}""", Unclear)]
    [InlineData("UpdateTaskStatus", """{"taskId":"TASK","status":"blocked"}""", Unclear)]
    [InlineData("UpdateTaskStatus", """{"status":2}""", "The assistant didn't name a task that is on this board.")]
    [InlineData("AssignTask", """{"taskId":"TASK"}""", "The assistant didn't name anyone who is a member of this board.")]
    [InlineData("AssignTask", """{"taskId":"5f0c2a52-6f0e-4d39-8f5c-0d4f4f3f9f11","assigneeEmployeeId":"MEMBER"}""", "The assistant didn't name a task that is on this board.")]
    [InlineData("SetDeadline", """{"taskId":"TASK","dueDate":"none"}""", "The assistant didn't say what the new deadline is.")]
    public async Task UnusableProposal_IsKeptAsFailed_AndChangesNothing(string toolName, string argumentsJson, string expectedReason)
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);

        await ProposeAsync(board, toolName, argumentsJson, atOnce: true);

        var saved = Assert.Single(dbContext.AgentActionAudits.AsNoTracking());
        Assert.Equal(AgentActionStatus.Failed, saved.Status);
        Assert.Equal(expectedReason, saved.ResultDetail);
        Assert.Equal("An action that can't be carried out", saved.Summary);
        var task = Assert.Single(dbContext.BoardTasks.AsNoTracking());
        Assert.Equal((BoardTaskStatus.Todo, board.Member.Id, null), (task.Status, task.AssigneeEmployeeId, task.DueDate));
    }

    [Fact]
    public async Task TaskOfAnotherBoard_CannotBeChanged()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        var other = new BoardWithAssistant(dbContext);

        var audit = await ProposeAsync(board, "UpdateTaskStatus", $$"""{"taskId":"{{other.Task.Id}}","status":2}""");

        Assert.Equal(AgentActionStatus.Failed, audit.Status);
        Assert.Equal("The assistant didn't name a task that is on this board.", audit.ResultDetail);
    }

    [Theory]
    [InlineData("\"in progress\"")]
    [InlineData("\"In_Progress\"")]
    [InlineData("\"InProgress\"")]
    [InlineData("\"1\"")]
    [InlineData("1")]
    public async Task Status_IsUnderstoodInWordsToo(string status)
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);

        var audit = await ProposeAsync(board, "UpdateTaskStatus", $$"""{"taskId":"TASK","status":{{status}}}""", atOnce: true);

        Assert.Equal(AgentActionStatus.Executed, audit.Status);
        Assert.Equal("Move \"Fix the handrail\" to In Progress", audit.Summary);
        Assert.Equal(BoardTaskStatus.InProgress, board.Task.Status);
    }

    [Theory]
    [InlineData("""{"title":"Order gloves"}""")]
    [InlineData("""{"title":"Order gloves","description":null,"assigneeEmployeeId":null,"dueDate":null}""")]
    [InlineData("""{"title":"Order gloves","assigneeEmployeeId":"unassigned","dueDate":"none"}""")]
    [InlineData("""{"title":"Order gloves","assigneeEmployeeId":"","dueDate":""}""")]
    public async Task WhatIsNotKnown_CanBeSaidInManyWays(string argumentsJson)
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);

        var audit = await ProposeAsync(board, "CreateTask", argumentsJson, atOnce: true);

        Assert.Equal(AgentActionStatus.Executed, audit.Status);
        Assert.Equal("Create task \"Order gloves\"", audit.Summary);
        var task = await dbContext.BoardTasks.SingleAsync(t => t.Id == audit.TargetTaskId);
        Assert.Equal(("Order gloves", null, null), (task.Title, task.AssigneeEmployeeId, task.DueDate));
    }

    [Fact]
    public async Task Proposal_SaysWhatItWouldDo_AndWaits()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);

        var create = await ProposeAsync(
            board, "CreateTask", """{"title":"Order gloves","assigneeEmployeeId":"MEMBER","dueDate":"2026-05-04"}""");
        var assign = await ProposeAsync(board, "AssignTask", """{"taskId":"TASK","assigneeEmployeeId":"OWNER"}""");
        var deadline = await ProposeAsync(board, "SetDeadline", """{"taskId":"TASK","dueDate":"2026-05-04"}""");

        Assert.Equal("Create task \"Order gloves\" assigned to Test Employee, due 4 May 2026", create.Summary);
        Assert.Equal("Assign \"Fix the handrail\" to Test HR", assign.Summary);
        Assert.Equal("Set deadline for \"Fix the handrail\" to 4 May 2026", deadline.Summary);
        Assert.All([create, assign, deadline], audit => Assert.Equal(AgentActionStatus.Proposed, audit.Status));
        var task = Assert.Single(dbContext.BoardTasks);
        Assert.Equal((board.Member.Id, null), (task.AssigneeEmployeeId, task.DueDate));
    }

    [Fact]
    public async Task Action_IsLimitedToWhatThePersonMayDoThemselves()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        var stranger = dbContext.AddEmployee(EmployeeRole.Employee);

        var audit = await ProposeAsync(
            board, "UpdateTaskStatus", """{"taskId":"TASK","status":2}""", atOnce: true, requestedBy: stranger);

        Assert.Equal(AgentActionStatus.Failed, audit.Status);
        Assert.Equal("Only board members can change this task's status.", audit.ResultDetail);
        Assert.Equal(BoardTaskStatus.Todo, board.Task.Status);
    }

    [Fact]
    public async Task TitleThatIsTooLong_FailsWithAReason_AndItsSummaryStillFits()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);

        var audit = await ProposeAsync(board, "CreateTask", $$"""{"title":"{{new string('x', 3000)}}"}""", atOnce: true);

        Assert.Equal(AgentActionStatus.Failed, audit.Status);
        Assert.Contains("200 characters", audit.ResultDetail);
        Assert.Equal(AgentActionAudit.MaxSummaryLength, audit.Summary.Length);
        Assert.Single(dbContext.BoardTasks);
    }

    [Fact]
    public async Task ActionThatCannotBeSaved_IsKeptAsFailed()
    {
        var database = Guid.NewGuid().ToString();
        ApplicationDbContext Open(params WhenSaving[] interceptors) => new(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(database).AddInterceptors(interceptors).Options);
        var refused = false;

        // The first thing that is saved from here on is the new task.
        using var setUp = Open();
        var board = new BoardWithAssistant(setUp);
        using var dbContext = Open(new WhenSaving(() =>
        {
            if (refused)
            {
                return Task.CompletedTask;
            }

            refused = true;
            throw new DbUpdateException("The database didn't want it.");
        }));
        var dispatcher = new AcmeHR.Infrastructure.Agents.AgentToolDispatcher(TestServices.BoardTasks(dbContext), dbContext);

        await dispatcher.CreateProposalAsync(
            board.Board.Id, null, board.Owner.Id, new AiToolCall("CreateTask", """{"title":"Order gloves"}"""),
            executeImmediately: true, CancellationToken.None);

        var saved = Assert.Single(setUp.AgentActionAudits.AsNoTracking());
        Assert.Equal((AgentActionStatus.Failed, "The database didn't want it."), (saved.Status, saved.ResultDetail));
        Assert.Single(setUp.BoardTasks.AsNoTracking());
    }
}
