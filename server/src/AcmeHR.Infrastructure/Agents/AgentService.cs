using AcmeHR.Application.Agents;
using AcmeHR.Application.Common;
using AcmeHR.Domain.Entities;
using AcmeHR.Infrastructure.Common;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AcmeHR.Infrastructure.Agents;

public class AgentService(
    ApplicationDbContext dbContext,
    IAiProvider aiProvider,
    IOptions<AiProviderSettings> aiProviderSettings,
    AgentToolDispatcher toolDispatcher,
    BoardContextBuilder boardContextBuilder) : IAgentService
{
    public async Task<Result<AgentConversationDto>> GetOrCreateConversationAsync(
        Guid boardId, Guid employeeId, CancellationToken cancellationToken = default)
    {
        var access = await CheckAccessAsync(boardId, employeeId, cancellationToken);
        if (access is null)
        {
            return Result<AgentConversationDto>.Failure("Board not found.");
        }
        if (!access.Value)
        {
            return Result<AgentConversationDto>.Failure("You are not a member of this board.");
        }

        var conversation = await GetOrCreateConversationEntityAsync(boardId, employeeId, cancellationToken);
        return Result<AgentConversationDto>.Success(ToDto(conversation));
    }

    public async Task<Result<IReadOnlyList<AgentMessageDto>>> GetMessagesAsync(
        Guid boardId, Guid employeeId, CancellationToken cancellationToken = default)
    {
        var access = await CheckAccessAsync(boardId, employeeId, cancellationToken);
        if (access is null)
        {
            return Result<IReadOnlyList<AgentMessageDto>>.Failure("Board not found.");
        }
        if (!access.Value)
        {
            return Result<IReadOnlyList<AgentMessageDto>>.Failure("You are not a member of this board.");
        }

        var conversation = await dbContext.AgentConversations
            .Include(c => c.Messages)
            .FirstOrDefaultAsync(c => c.BoardId == boardId && c.EmployeeId == employeeId, cancellationToken);

        if (conversation is null)
        {
            return Result<IReadOnlyList<AgentMessageDto>>.Success(Array.Empty<AgentMessageDto>());
        }

        // A question and its answer used to be saved with the same time.
        var messages = conversation.Messages
            .OrderBy(m => m.CreatedAtUtc)
            .ThenBy(m => m.Role)
            .Select(ToDto)
            .ToList();

        return Result<IReadOnlyList<AgentMessageDto>>.Success(messages);
    }

    public async Task<Result<AgentChatTurnResultDto>> SendMessageAsync(
        Guid boardId, Guid employeeId, SendAgentMessageRequest request, CancellationToken cancellationToken = default)
    {
        var access = await CheckAccessAsync(boardId, employeeId, cancellationToken);
        if (access is null)
        {
            return Result<AgentChatTurnResultDto>.Failure("Board not found.");
        }
        if (!access.Value)
        {
            return Result<AgentChatTurnResultDto>.Failure("You are not a member of this board.");
        }

        var conversation = await GetOrCreateConversationEntityAsync(boardId, employeeId, cancellationToken);

        var maxHistory = aiProviderSettings.Value.MaxHistoryMessages;
        var latestMessages = await dbContext.AgentMessages
            .Where(m => m.ConversationId == conversation.Id)
            .OrderByDescending(m => m.CreatedAtUtc)
            .Take(maxHistory)
            .ToListAsync(cancellationToken);
        var history = latestMessages
            .OrderBy(m => m.CreatedAtUtc)
            .ThenBy(m => m.Role)
            .Select(m => new AiChatMessage(m.Role == Domain.Enums.AgentMessageRole.User ? "user" : "assistant", m.Content))
            .ToList();

        var boardContext = await boardContextBuilder.BuildAsync(boardId, cancellationToken);

        var response = await aiProvider.GetChatResponseAsync(
            new AiChatRequest(boardContext, history, request.Content, ToolsEnabled: true), cancellationToken);

        var now = DateTime.UtcNow;
        if (latestMessages.FirstOrDefault() is { } lastMessage && lastMessage.CreatedAtUtc >= now)
        {
            // The clock can be behind the last answer, and the messages are sorted by their time.
            now = lastMessage.CreatedAtUtc.AddMilliseconds(1);
        }
        var userMessage = new AgentMessage
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            Role = Domain.Enums.AgentMessageRole.User,
            Content = request.Content,
            CreatedAtUtc = now,
        };
        var assistantMessage = new AgentMessage
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            Role = Domain.Enums.AgentMessageRole.Assistant,
            Content = response.ReplyText.Shorten(AgentMessage.MaxContentLength),
            // Later than the question, or nothing would tell which of the two came first.
            CreatedAtUtc = now.AddMilliseconds(1),
        };

        dbContext.AgentMessages.Add(userMessage);
        dbContext.AgentMessages.Add(assistantMessage);
        conversation.LastMessageAtUtc = now;
        await dbContext.SaveChangesAsync(cancellationToken);

        var proposedActions = new List<AgentActionAuditDto>();
        if (response.ProposedToolCalls.Count > 0)
        {
            var settings = await dbContext.AgentBoardSettings.FirstOrDefaultAsync(s => s.BoardId == boardId, cancellationToken);
            var autoExecute = settings?.AutoExecuteEnabled ?? false;

            foreach (var toolCall in response.ProposedToolCalls)
            {
                var audit = await toolDispatcher.CreateProposalAsync(
                    boardId, conversation.Id, employeeId, toolCall, autoExecute, cancellationToken);
                proposedActions.Add(await ToActionDtoAsync(audit, cancellationToken));
            }
        }

        return Result<AgentChatTurnResultDto>.Success(
            new AgentChatTurnResultDto(ToDto(userMessage), ToDto(assistantMessage), proposedActions));
    }

    public async Task<Result<AgentSummaryDto>> GetStandupSummaryAsync(
        Guid boardId, Guid employeeId, DateOnly? sinceDate, CancellationToken cancellationToken = default)
    {
        var access = await CheckAccessAsync(boardId, employeeId, cancellationToken);
        if (access is null)
        {
            return Result<AgentSummaryDto>.Failure("Board not found.");
        }
        if (!access.Value)
        {
            return Result<AgentSummaryDto>.Failure("You are not a member of this board.");
        }

        var boardContext = await boardContextBuilder.BuildAsync(boardId, cancellationToken);
        var summary = await aiProvider.SummarizeAsync(new AiSummaryRequest(boardContext, sinceDate), cancellationToken);
        return Result<AgentSummaryDto>.Success(new AgentSummaryDto(summary));
    }

    public async Task<Result<AgentTaskSuggestionDto>> SuggestTaskFieldsAsync(
        Guid boardId, Guid employeeId, SuggestTaskFieldsRequest request, CancellationToken cancellationToken = default)
    {
        var access = await CheckAccessAsync(boardId, employeeId, cancellationToken);
        if (access is null)
        {
            return Result<AgentTaskSuggestionDto>.Failure("Board not found.");
        }
        if (!access.Value)
        {
            return Result<AgentTaskSuggestionDto>.Failure("You are not a member of this board.");
        }

        var boardContext = await boardContextBuilder.BuildAsync(boardId, cancellationToken);
        var suggestion = await aiProvider.SuggestTaskFieldsAsync(
            new AiTaskSuggestionRequest(boardContext, request.TitleDraft, request.DescriptionDraft), cancellationToken);

        // A language model can also suggest someone who isn't on the board, or a day that has passed.
        var assignee = boardContext.Members.FirstOrDefault(m => m.EmployeeId == suggestion.SuggestedAssigneeEmployeeId);
        var hasDueDate = suggestion.SuggestedDueDate >= DateOnly.FromDateTime(DateTime.UtcNow);

        return Result<AgentTaskSuggestionDto>.Success(new AgentTaskSuggestionDto(
            assignee?.EmployeeId,
            assignee?.FullName,
            assignee is null ? null : suggestion.SuggestedAssigneeReason,
            hasDueDate ? suggestion.SuggestedDueDate : null,
            hasDueDate ? suggestion.SuggestedDueDateReason : null,
            suggestion.SuggestedPriorityLabel,
            suggestion.SuggestedPriorityReason));
    }

    private async Task<AgentConversation> GetOrCreateConversationEntityAsync(
        Guid boardId, Guid employeeId, CancellationToken cancellationToken)
    {
        var conversation = await dbContext.AgentConversations
            .FirstOrDefaultAsync(c => c.BoardId == boardId && c.EmployeeId == employeeId, cancellationToken);

        if (conversation is not null)
        {
            return conversation;
        }

        conversation = new AgentConversation
        {
            Id = Guid.NewGuid(),
            BoardId = boardId,
            EmployeeId = employeeId,
        };
        dbContext.AgentConversations.Add(conversation);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsDuplicate())
        {
            // The same person started it at the same moment, such as in another tab.
            dbContext.DiscardUnsavedChanges();
            return await dbContext.AgentConversations
                .FirstAsync(c => c.BoardId == boardId && c.EmployeeId == employeeId, cancellationToken);
        }

        return conversation;
    }

    private async Task<bool?> CheckAccessAsync(Guid boardId, Guid requesterId, CancellationToken cancellationToken)
    {
        var board = await dbContext.Boards.FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);
        if (board is null)
        {
            return null;
        }

        if (board.OwnerEmployeeId == requesterId)
        {
            return true;
        }

        return await dbContext.BoardMembers.AnyAsync(m => m.BoardId == boardId && m.EmployeeId == requesterId, cancellationToken);
    }

    private async Task<AgentActionAuditDto> ToActionDtoAsync(AgentActionAudit audit, CancellationToken cancellationToken)
    {
        var requestedBy = await dbContext.Employees.FindAsync([audit.RequestedByEmployeeId], cancellationToken);
        Employee? decidedBy = audit.DecidedByEmployeeId is { } decidedId
            ? await dbContext.Employees.FindAsync([decidedId], cancellationToken)
            : null;

        return new AgentActionAuditDto(
            audit.Id,
            audit.BoardId,
            audit.ToolName,
            audit.Summary,
            audit.TargetTaskId,
            audit.Status,
            audit.ResultDetail,
            audit.RequestedByEmployeeId,
            requestedBy?.FullName ?? "Unknown",
            audit.DecidedByEmployeeId,
            decidedBy?.FullName,
            audit.DecidedAtUtc,
            audit.CreatedAtUtc,
            audit.ExecutedAtUtc);
    }

    private static AgentConversationDto ToDto(AgentConversation conversation) =>
        new(conversation.Id, conversation.BoardId, conversation.CreatedAtUtc, conversation.LastMessageAtUtc);

    private static AgentMessageDto ToDto(AgentMessage message) =>
        new(message.Id, message.Role, message.Content, message.CreatedAtUtc);
}
