using AcmeHR.Application.Common;
using AcmeHR.Application.Notifications;
using AcmeHR.Domain.Entities;
using AcmeHR.Infrastructure.Common;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Notifications;

public class NotificationService(ApplicationDbContext dbContext) : INotificationService
{
    public async Task CreateAsync(Guid recipientEmployeeId, string message, string? link, CancellationToken cancellationToken = default)
    {
        AddForMany([recipientEmployeeId], message, link);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task CreateForManyAsync(
        IEnumerable<Guid> recipientEmployeeIds, string message, string? link, CancellationToken cancellationToken = default)
    {
        AddForMany(recipientEmployeeIds, message, link);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public void AddForMany(IEnumerable<Guid> recipientEmployeeIds, string message, string? link)
    {
        var now = DateTime.UtcNow;
        dbContext.Notifications.AddRange(recipientEmployeeIds.Select(id => new Notification
        {
            Id = Guid.NewGuid(),
            RecipientEmployeeId = id,
            // A long title or name can make a message longer than its column.
            Message = message.Shorten(Notification.MaxMessageLength),
            // Half a link leads nowhere, so one that doesn't fit is left out.
            Link = link?.Length > Notification.MaxLinkLength ? null : link,
            CreatedAtUtc = now,
        }));
    }

    public async Task<IReadOnlyList<NotificationDto>> GetMineAsync(Guid employeeId, CancellationToken cancellationToken = default)
    {
        var notifications = await dbContext.Notifications
            .Where(n => n.RecipientEmployeeId == employeeId)
            .OrderByDescending(n => n.CreatedAtUtc)
            .Take(50)
            .ToListAsync(cancellationToken);

        return notifications.Select(ToDto).ToList();
    }

    public async Task<int> GetUnreadCountAsync(Guid employeeId, CancellationToken cancellationToken = default) =>
        await dbContext.Notifications.CountAsync(n => n.RecipientEmployeeId == employeeId && !n.IsRead, cancellationToken);

    public async Task<Result<bool>> MarkAsReadAsync(Guid notificationId, Guid employeeId, CancellationToken cancellationToken = default)
    {
        var notification = await dbContext.Notifications
            .FirstOrDefaultAsync(n => n.Id == notificationId, cancellationToken);

        if (notification is null || notification.RecipientEmployeeId != employeeId)
        {
            return Result<bool>.Failure("Notification not found.");
        }

        notification.IsRead = true;
        await dbContext.SaveChangesAsync(cancellationToken);

        return Result<bool>.Success(true);
    }

    public async Task MarkAllAsReadAsync(Guid employeeId, CancellationToken cancellationToken = default)
    {
        var unread = await dbContext.Notifications
            .Where(n => n.RecipientEmployeeId == employeeId && !n.IsRead)
            .ToListAsync(cancellationToken);

        foreach (var notification in unread)
        {
            notification.IsRead = true;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static NotificationDto ToDto(Notification notification) =>
        new(notification.Id, notification.Message, notification.Link, notification.IsRead, notification.CreatedAtUtc);
}
