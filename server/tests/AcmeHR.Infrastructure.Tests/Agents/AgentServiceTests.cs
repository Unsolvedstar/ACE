using AcmeHR.Application.Agents;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Agents;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace AcmeHR.Infrastructure.Tests.Agents;

public class AgentServiceTests
{
    /// <summary>Gives the answers of the test, and keeps what it was asked.</summary>
    private sealed class PreparedModel : IAiProvider
    {
        public AiChatResponse Answer { get; init; } = new("Fine, thanks.", []);
        public AiTaskSuggestion Suggestion { get; init; } = new(null, null, null, null, null, null);
        public List<AiChatRequest> Asked { get; } = [];

        public Task<AiChatResponse> GetChatResponseAsync(AiChatRequest request, CancellationToken cancellationToken = default)
        {
            Asked.Add(request);
            return Task.FromResult(Answer);
        }

        public Task<string> SummarizeAsync(AiSummaryRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult("A summary");

        public Task<AiTaskSuggestion> SuggestTaskFieldsAsync(AiTaskSuggestionRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(Suggestion);
    }

    private static AgentService CreateService(ApplicationDbContext dbContext, IAiProvider model, int maxHistoryMessages = 20) => new(
        dbContext,
        model,
        Options.Create(new AiProviderSettings { MaxHistoryMessages = maxHistoryMessages }),
        new AgentToolDispatcher(TestServices.BoardTasks(dbContext), dbContext),
        new BoardContextBuilder(dbContext));

    [Fact]
    public async Task Messages_ShowEveryAnswerBelowItsQuestion()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        var service = CreateService(dbContext, new PreparedModel());

        for (var i = 1; i <= 3; i++)
        {
            await service.SendMessageAsync(board.Board.Id, board.Member.Id, new SendAgentMessageRequest($"Question {i}"));
        }

        var messages = (await service.GetMessagesAsync(board.Board.Id, board.Member.Id)).Value!;
        Assert.Equal(
            ["Question 1", "Fine, thanks.", "Question 2", "Fine, thanks.", "Question 3", "Fine, thanks."],
            messages.Select(m => m.Content));
        Assert.True(messages[0].CreatedAtUtc < messages[1].CreatedAtUtc);
    }

    [Fact]
    public async Task MessagesSavedAtTheSameMoment_AreStillInOrder_ForThePersonAndForTheModel()
    {
        // The way all conversations were saved before.
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        var conversation = new AgentConversation { Id = Guid.NewGuid(), BoardId = board.Board.Id, EmployeeId = board.Member.Id };
        dbContext.AgentConversations.Add(conversation);
        for (var i = 0; i < 6; i++)
        {
            var at = DateTime.UtcNow.AddMinutes(i - 10);
            AgentMessage Message(AgentMessageRole role) =>
                new() { Id = Guid.NewGuid(), ConversationId = conversation.Id, Role = role, Content = $"{role} {i}", CreatedAtUtc = at };
            dbContext.AgentMessages.AddRange(Message(AgentMessageRole.Assistant), Message(AgentMessageRole.User));
        }
        dbContext.SaveChanges();
        dbContext.ChangeTracker.Clear();
        var model = new PreparedModel();
        var service = CreateService(dbContext, model);
        var expected = Enumerable.Range(0, 6).SelectMany(i => new[] { $"User {i}", $"Assistant {i}" }).ToList();

        var messages = (await service.GetMessagesAsync(board.Board.Id, board.Member.Id)).Value!;
        await service.SendMessageAsync(board.Board.Id, board.Member.Id, new SendAgentMessageRequest("And now?"));

        Assert.Equal(expected, messages.Select(m => m.Content));
        Assert.Equal(expected, Assert.Single(model.Asked).History.Select(m => m.Content));
    }

    [Fact]
    public async Task NextQuestion_ComesAfterTheLastAnswer_EvenIfTheClockSaysOtherwise()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        var service = CreateService(dbContext, new PreparedModel());
        await service.SendMessageAsync(board.Board.Id, board.Member.Id, new SendAgentMessageRequest("First"));
        foreach (var message in dbContext.AgentMessages)
        {
            // As if the clock of the server had been set back since.
            message.CreatedAtUtc = message.CreatedAtUtc.AddMinutes(5);
        }
        dbContext.SaveChanges();

        await service.SendMessageAsync(board.Board.Id, board.Member.Id, new SendAgentMessageRequest("Second"));

        var messages = (await service.GetMessagesAsync(board.Board.Id, board.Member.Id)).Value!;
        Assert.Equal(["First", "Fine, thanks.", "Second", "Fine, thanks."], messages.Select(m => m.Content));
    }

    [Fact]
    public async Task Model_IsOnlyToldTheLatestMessages()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        var model = new PreparedModel();
        var service = CreateService(dbContext, model, maxHistoryMessages: 2);

        foreach (var question in new[] { "First", "Second", "Third" })
        {
            await service.SendMessageAsync(board.Board.Id, board.Member.Id, new SendAgentMessageRequest(question));
        }

        Assert.Equal([("user", "Second"), ("assistant", "Fine, thanks.")], model.Asked[2].History.Select(m => (m.Role, m.Content)));
    }

    [Fact]
    public async Task VeryLongAnswer_IsCutOff()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        var service = CreateService(dbContext, new PreparedModel { Answer = new AiChatResponse(new string('x', 9000), []) });

        var result = await service.SendMessageAsync(board.Board.Id, board.Member.Id, new SendAgentMessageRequest("Tell me more"));

        Assert.Equal(AgentMessage.MaxContentLength, result.Value!.AssistantMessage.Content.Length);
    }

    [Fact]
    public async Task UnusableProposal_DoesNotGetInTheWayOfTheOthers()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        var answer = new AiChatResponse(
            "On it.",
            [new AiToolCall("CreateTask", "{}"), new AiToolCall("CreateTask", """{"title":"Order gloves"}""")]);
        var service = CreateService(dbContext, new PreparedModel { Answer = answer });

        var result = await service.SendMessageAsync(board.Board.Id, board.Member.Id, new SendAgentMessageRequest("Create two tasks"));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(
            [AgentActionStatus.Failed, AgentActionStatus.Proposed], result.Value!.ProposedActions.Select(action => action.Status));
    }

    [Fact]
    public async Task ConversationStartedTwiceAtOnce_IsOneConversation()
    {
        var database = Guid.NewGuid().ToString();
        ApplicationDbContext Open(params WhenSaving[] interceptors) => new(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(database).AddInterceptors(interceptors).Options);
        using var setUp = Open();
        var board = new BoardWithAssistant(setUp);
        AgentConversation? first = null;

        // Another tab is a moment faster, which this database wouldn't mind by itself.
        using var dbContext = Open(new WhenSaving(async () =>
        {
            if (first is not null)
            {
                return;
            }

            first = new AgentConversation { Id = Guid.NewGuid(), BoardId = board.Board.Id, EmployeeId = board.Member.Id };
            setUp.AgentConversations.Add(first);
            await setUp.SaveChangesAsync();
            throw new DbUpdateException(
                "Could not save.", new PostgresException("refused", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation));
        }));

        var result = await CreateService(dbContext, new PreparedModel())
            .SendMessageAsync(board.Board.Id, board.Member.Id, new SendAgentMessageRequest("Hello"));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(first!.Id, Assert.Single(setUp.AgentConversations.AsNoTracking()).Id);
        Assert.All(setUp.AgentMessages.AsNoTracking(), message => Assert.Equal(first.Id, message.ConversationId));
        Assert.Equal(2, setUp.AgentMessages.Count());
    }

    [Fact]
    public async Task Suggestion_OnlyNamesMembers_AndDaysThatAreStillToCome()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var request = new SuggestTaskFieldsRequest("Order gloves", null);

        var usable = await CreateService(dbContext, new PreparedModel
        {
            Suggestion = new AiTaskSuggestion(board.Member.Id, "Has time.", today.AddDays(3), "Soon enough.", "Normal", "Not urgent."),
        }).SuggestTaskFieldsAsync(board.Board.Id, board.Owner.Id, request);
        var unusable = await CreateService(dbContext, new PreparedModel
        {
            Suggestion = new AiTaskSuggestion(Guid.NewGuid(), "Made up.", today.AddDays(-400), "Long ago.", "Normal", "Not urgent."),
        }).SuggestTaskFieldsAsync(board.Board.Id, board.Owner.Id, request);

        Assert.Equal(
            new AgentTaskSuggestionDto(
                board.Member.Id, "Test Employee", "Has time.", today.AddDays(3), "Soon enough.", "Normal", "Not urgent."),
            usable.Value);
        Assert.Equal(new AgentTaskSuggestionDto(null, null, null, null, null, "Normal", "Not urgent."), unusable.Value);
    }

    [Fact]
    public async Task Model_IsNotToldAboutPeopleWhoHaveLeft()
    {
        using var dbContext = TestDbContextFactory.Create();
        var board = new BoardWithAssistant(dbContext);
        board.Member.IsActive = false;
        dbContext.SaveChanges();
        var model = new PreparedModel();

        await CreateService(dbContext, model).SendMessageAsync(
            board.Board.Id, board.Owner.Id, new SendAgentMessageRequest("Who has the least to do?"));

        Assert.Equal(board.Owner.Id, Assert.Single(Assert.Single(model.Asked).Board.Members).EmployeeId);
    }
}
