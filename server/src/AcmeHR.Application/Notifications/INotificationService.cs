using AcmeHR.Application.Common;

namespace AcmeHR.Application.Notifications;

public interface INotificationService
{
    Task CreateAsync(Guid recipientEmployeeId, string message, string? link, CancellationToken cancellationToken = default);

    Task CreateForManyAsync(IEnumerable<Guid> recipientEmployeeIds, string message, string? link, CancellationToken cancellationToken = default);

    // Doesn't save them: they are saved together with what they are about, in the caller's own next save.
    void AddForMany(IEnumerable<Guid> recipientEmployeeIds, string message, string? link);

    Task<IReadOnlyList<NotificationDto>> GetMineAsync(Guid employeeId, CancellationToken cancellationToken = default);

    Task<int> GetUnreadCountAsync(Guid employeeId, CancellationToken cancellationToken = default);

    Task<Result<bool>> MarkAsReadAsync(Guid notificationId, Guid employeeId, CancellationToken cancellationToken = default);

    Task MarkAllAsReadAsync(Guid employeeId, CancellationToken cancellationToken = default);
}
