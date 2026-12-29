using AcmeHR.Application.Common;
using AcmeHR.Application.Notifications;
using AcmeHR.Application.Workflows;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Workflows.Actions;

internal static class NotificationActionExecutor
{
    public static async Task<Result<string>> ExecuteAsync(
        WorkflowNodeDto node,
        Guid workflowOwnerEmployeeId,
        ApplicationDbContext dbContext,
        INotificationService notificationService,
        CancellationToken cancellationToken)
    {
        var recipientEmployeeId = node.Data.GetGuid("recipientEmployeeId");
        var message = node.Data.GetStringOrNull("message");

        if (recipientEmployeeId is null || string.IsNullOrWhiteSpace(message))
        {
            return Result<string>.Failure("Notification node is missing a recipient or message.");
        }

        if (!await dbContext.Employees.AnyAsync(e => e.Id == recipientEmployeeId && e.IsActive, cancellationToken))
        {
            return Result<string>.Failure("The recipient of this notification doesn't exist or has been deactivated.");
        }

        // Everyone can make workflows. Without a name, a message could pass for one from the system itself.
        if (recipientEmployeeId != workflowOwnerEmployeeId)
        {
            var owner = await dbContext.Employees.FirstAsync(e => e.Id == workflowOwnerEmployeeId, cancellationToken);
            message = $"{owner.FullName}: {message}";
        }

        // Only to a page of the portal. One that starts with "//" would lead to another website.
        var link = node.Data.GetStringOrNull("link")?.Trim();
        if (link is not null && (!link.StartsWith('/') || link.StartsWith("//") || link.Contains('\\')))
        {
            link = null;
        }

        await notificationService.CreateAsync(recipientEmployeeId.Value, message, link, cancellationToken);

        return Result<string>.Success("""{"sent":true}""");
    }
}
