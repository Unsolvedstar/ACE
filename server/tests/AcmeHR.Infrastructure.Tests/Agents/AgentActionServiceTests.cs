using AcmeHR.Application.Agents;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Agents;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AcmeHR.Infrastructure.Tests.Agents;

public class AgentActionServiceTests
{
    private static Task<AgentActionAudit> ProposeNewTaskAsync(BoardWithAssistant board, string assignee = "MEMBER") =>
        board.Dispatcher.CreateProposalAsync(
            board.Board.Id, null, board.Member.Id,
            new AiToolCall("CreateTask", board.WithIds($$"""{"title":"Order gloves","assigneeEmployeeId":"{{assignee}}"}""")),
            executeImmediately: false, CancellationToken.None);

    [Fact]
    public async Task Approve_CarriesOutTheActionOnce()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        var service = new AgentActionService(dbContext, board.Dispatcher);
        var proposal = await ProposeNewTaskAsync(board);

        var approved = await service.ApproveAsync(board.Board.Id, proposal.Id, board.Owner.Id);
        var again = await service.ApproveAsync(board.Board.Id, proposal.Id, board.Owner.Id);

        Assert.True(approved.Succeeded, approved.Error);
        Assert.Equal((AgentActionStatus.Executed, "Test HR"), (approved.Value!.Status, approved.Value.DecidedByEmployeeName));
        Assert.Equal("This action has already been decided.", again.Error);
        var task = Assert.Single(dbContext.BoardTasks, t => t.Title == "Order gloves");
        Assert.Equal((board.Member.Id, board.Member.Id), (task.CreatedByEmployeeId, task.AssigneeEmployeeId));
    }

    [Fact]
    public async Task Approve_WhenTheActionIsNoLongerPossible_SaysWhy()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        var proposal = await ProposeNewTaskAsync(board);
        board.Member.IsActive = false;
        dbContext.SaveChanges();

        var result = await new AgentActionService(dbContext, board.Dispatcher)
            .ApproveAsync(board.Board.Id, proposal.Id, board.Owner.Id);

        Assert.Equal(AgentActionStatus.Failed, result.Value!.Status);
        Assert.Equal("The assignee must be an active member of this board.", result.Value.ResultDetail);
        Assert.Equal(board.Owner.Id, result.Value.DecidedByEmployeeId);
        Assert.DoesNotContain(dbContext.BoardTasks, t => t.Title == "Order gloves");
    }

    [Fact]
    public async Task Approve_ByAMemberWithoutTheRightRole_IsRefused()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        var proposal = await ProposeNewTaskAsync(board);

        var result = await new AgentActionService(dbContext, board.Dispatcher)
            .ApproveAsync(board.Board.Id, proposal.Id, board.Member.Id);

        Assert.Equal("You are not authorized to approve actions on this board.", result.Error);
        Assert.Equal(AgentActionStatus.Proposed, proposal.Status);
    }

    [Fact]
    public async Task Approve_AfterSomeoneElseJustRejected_IsRefused()
    {
        var database = Guid.NewGuid().ToString();
        ApplicationDbContext Open(params WhenSaving[] interceptors) => new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(database)
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(interceptors)
            .Options);
        AgentActionService Service(ApplicationDbContext dbContext) =>
            new(dbContext, new AgentToolDispatcher(TestServices.BoardTasks(dbContext), dbContext));

        using var setUp = Open();
        var board = new BoardWithAssistant(setUp);
        var proposal = await ProposeNewTaskAsync(board);
        var hasRejected = false;
        using var dbContext = Open(new WhenSaving(async () =>
        {
            if (hasRejected)
            {
                return;
            }

            hasRejected = true;
            using var other = Open();
            var rejected = await Service(other).RejectAsync(
                board.Board.Id, proposal.Id, board.Owner.Id, new RejectAgentActionRequest("Not needed"));
            Assert.True(rejected.Succeeded, rejected.Error);
        }));

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            Service(dbContext).ApproveAsync(board.Board.Id, proposal.Id, board.Owner.Id));

        using var afterwards = Open();
        var saved = await afterwards.AgentActionAudits.SingleAsync();
        Assert.Equal((AgentActionStatus.Rejected, "Not needed"), (saved.Status, saved.ResultDetail));
    }
}
