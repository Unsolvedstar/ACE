using System.Text.Json;
using AcmeHR.Application.Agents;
using AcmeHR.Application.Boards;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Common;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Agents;

/// <summary>
/// Translates an AiToolCall proposed by the agent into a call against the existing, already
/// board-membership-authorized IBoardTaskService — no new mutation methods or permission logic
/// are added, this is a thin translator plus an audit trail. Every dispatched call is attributed
/// to AgentActionAudit.RequestedByEmployeeId (the human whose chat turn triggered it), whether it
/// executes immediately or later once a manager approves it.
/// </summary>
public class AgentToolDispatcher(IBoardTaskService boardTaskService, ApplicationDbContext dbContext)
{
    // Everything is optional, since a model can leave out anything. DescribeAsync says what's missing.
    private record CreateTaskArgs(string? Title, string? Description, Guid? AssigneeEmployeeId, DateOnly? DueDate);
    private record UpdateTaskStatusArgs(Guid? TaskId, BoardTaskStatus? Status);
    private record AssignTaskArgs(Guid? TaskId, Guid? AssigneeEmployeeId);
    private record SetDeadlineArgs(Guid? TaskId, DateOnly? DueDate);

    /// <summary>The message is meant for the person who is talking to the assistant.</summary>
    private sealed class UnusableToolCallException(string message) : Exception(message);

    public async Task<AgentActionAudit> CreateProposalAsync(
        Guid boardId, Guid? conversationId, Guid requestedByEmployeeId, AiToolCall toolCall,
        bool executeImmediately, CancellationToken cancellationToken)
    {
        var audit = new AgentActionAudit
        {
            Id = Guid.NewGuid(),
            BoardId = boardId,
            ConversationId = conversationId,
            RequestedByEmployeeId = requestedByEmployeeId,
            ArgumentsJson = toolCall.ArgumentsJson,
        };

        try
        {
            if (!Enum.TryParse<AgentToolName>(toolCall.ToolName, out var toolName) || !Enum.IsDefined(toolName))
            {
                throw new UnusableToolCallException("The assistant proposed an action this system doesn't support.");
            }

            audit.ToolName = toolName;
            var (summary, taskId) = await DescribeAsync(boardId, toolName, toolCall.ArgumentsJson, cancellationToken);
            audit.Summary = summary.Shorten(AgentActionAudit.MaxSummaryLength);
            audit.TargetTaskId = taskId;
        }
        catch (Exception ex) when (ex is UnusableToolCallException or JsonException)
        {
            audit.Status = AgentActionStatus.Failed;
            audit.Summary = "An action that can't be carried out";
            audit.ResultDetail = ex is UnusableToolCallException
                ? ex.Message
                : "The assistant wasn't clear about what to do. Please try to ask for it in other words.";
            dbContext.AgentActionAudits.Add(audit);
            await dbContext.SaveChangesAsync(cancellationToken);
            return audit;
        }

        if (executeImmediately)
        {
            await ExecuteCoreAsync(audit, cancellationToken);
        }

        dbContext.AgentActionAudits.Add(audit);
        await dbContext.SaveChangesAsync(cancellationToken);
        return audit;
    }

    public async Task ExecuteAsync(AgentActionAudit audit, CancellationToken cancellationToken)
    {
        await ExecuteCoreAsync(audit, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task ExecuteCoreAsync(AgentActionAudit audit, CancellationToken cancellationToken)
    {
        try
        {
            switch (audit.ToolName)
            {
                case AgentToolName.CreateTask:
                {
                    var args = Deserialize<CreateTaskArgs>(audit.ArgumentsJson);
                    var result = await boardTaskService.CreateAsync(
                        audit.BoardId, audit.RequestedByEmployeeId,
                        new CreateBoardTaskRequest(args.Title!, args.Description, args.AssigneeEmployeeId, args.DueDate),
                        cancellationToken);
                    if (!result.Succeeded)
                    {
                        throw new InvalidOperationException(result.Error);
                    }
                    audit.TargetTaskId = result.Value!.Id;
                    audit.ResultDetail = "Task created.";
                    break;
                }
                case AgentToolName.UpdateTaskStatus:
                {
                    var args = Deserialize<UpdateTaskStatusArgs>(audit.ArgumentsJson);
                    var result = await boardTaskService.ChangeStatusAsync(
                        audit.BoardId, args.TaskId!.Value, audit.RequestedByEmployeeId,
                        new ChangeTaskStatusRequest(args.Status!.Value), cancellationToken);
                    if (!result.Succeeded)
                    {
                        throw new InvalidOperationException(result.Error);
                    }
                    audit.ResultDetail = "Status updated.";
                    break;
                }
                case AgentToolName.AssignTask:
                {
                    var args = Deserialize<AssignTaskArgs>(audit.ArgumentsJson);
                    var current = await boardTaskService.GetByIdAsync(
                        audit.BoardId, args.TaskId!.Value, audit.RequestedByEmployeeId, cancellationToken);
                    if (!current.Succeeded)
                    {
                        throw new InvalidOperationException(current.Error);
                    }
                    var result = await boardTaskService.UpdateAsync(
                        audit.BoardId, args.TaskId!.Value, audit.RequestedByEmployeeId,
                        new UpdateBoardTaskRequest(current.Value!.Title, current.Value.Description, args.AssigneeEmployeeId, current.Value.DueDate),
                        cancellationToken);
                    if (!result.Succeeded)
                    {
                        throw new InvalidOperationException(result.Error);
                    }
                    audit.ResultDetail = "Assignee updated.";
                    break;
                }
                case AgentToolName.SetDeadline:
                {
                    var args = Deserialize<SetDeadlineArgs>(audit.ArgumentsJson);
                    var current = await boardTaskService.GetByIdAsync(
                        audit.BoardId, args.TaskId!.Value, audit.RequestedByEmployeeId, cancellationToken);
                    if (!current.Succeeded)
                    {
                        throw new InvalidOperationException(current.Error);
                    }
                    var result = await boardTaskService.UpdateAsync(
                        audit.BoardId, args.TaskId!.Value, audit.RequestedByEmployeeId,
                        new UpdateBoardTaskRequest(current.Value!.Title, current.Value.Description, current.Value.AssigneeEmployeeId, args.DueDate),
                        cancellationToken);
                    if (!result.Succeeded)
                    {
                        throw new InvalidOperationException(result.Error);
                    }
                    audit.ResultDetail = "Deadline updated.";
                    break;
                }
            }

            audit.Status = AgentActionStatus.Executed;
            audit.ExecutedAtUtc = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            dbContext.DiscardUnsavedChanges();
            audit.Status = AgentActionStatus.Failed;
            audit.ResultDetail = ex.Message.Shorten(AgentActionAudit.MaxResultDetailLength);
        }
    }

    private async Task<(string Summary, Guid? TaskId)> DescribeAsync(
        Guid boardId, AgentToolName toolName, string argumentsJson, CancellationToken cancellationToken)
    {
        switch (toolName)
        {
            case AgentToolName.CreateTask:
            {
                var args = Deserialize<CreateTaskArgs>(argumentsJson);
                if (string.IsNullOrWhiteSpace(args.Title))
                {
                    throw new UnusableToolCallException("The assistant didn't say what the new task is called.");
                }

                var assigneeText = args.AssigneeEmployeeId is not null
                    ? $" assigned to {await GetMemberNameAsync(boardId, args.AssigneeEmployeeId, cancellationToken)}"
                    : string.Empty;
                var dueText = args.DueDate is { } due ? $", due {due:d MMM yyyy}" : string.Empty;
                return ($"Create task \"{args.Title}\"{assigneeText}{dueText}", null);
            }
            case AgentToolName.UpdateTaskStatus:
            {
                var args = Deserialize<UpdateTaskStatusArgs>(argumentsJson);
                var title = await GetTaskTitleAsync(boardId, args.TaskId, cancellationToken);
                var status = args.Status ?? throw new UnusableToolCallException("The assistant didn't say where to move the task.");
                return ($"Move \"{title}\" to {status.ToWords()}", args.TaskId);
            }
            case AgentToolName.AssignTask:
            {
                var args = Deserialize<AssignTaskArgs>(argumentsJson);
                var title = await GetTaskTitleAsync(boardId, args.TaskId, cancellationToken);
                var name = await GetMemberNameAsync(boardId, args.AssigneeEmployeeId, cancellationToken);
                return ($"Assign \"{title}\" to {name}", args.TaskId);
            }
            default:
            {
                var args = Deserialize<SetDeadlineArgs>(argumentsJson);
                var title = await GetTaskTitleAsync(boardId, args.TaskId, cancellationToken);
                var dueDate = args.DueDate ?? throw new UnusableToolCallException("The assistant didn't say what the new deadline is.");
                return ($"Set deadline for \"{title}\" to {dueDate:d MMM yyyy}", args.TaskId);
            }
        }
    }

    // A model can also make up an id. Only what's on this board counts.
    private async Task<string> GetMemberNameAsync(Guid boardId, Guid? employeeId, CancellationToken cancellationToken)
    {
        var member = await dbContext.BoardMembers
            .Include(m => m.Employee)
            .FirstOrDefaultAsync(m => m.BoardId == boardId && m.EmployeeId == employeeId, cancellationToken);

        return member?.Employee?.FullName
            ?? throw new UnusableToolCallException("The assistant didn't name anyone who is a member of this board.");
    }

    private async Task<string> GetTaskTitleAsync(Guid boardId, Guid? taskId, CancellationToken cancellationToken) =>
        await dbContext.BoardTasks
            .Where(t => t.Id == taskId && t.BoardId == boardId)
            .Select(t => t.Title)
            .FirstOrDefaultAsync(cancellationToken)
        ?? throw new UnusableToolCallException("The assistant didn't name a task that is on this board.");

    private static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, ModelJson.Options) ?? throw new JsonException();
}
