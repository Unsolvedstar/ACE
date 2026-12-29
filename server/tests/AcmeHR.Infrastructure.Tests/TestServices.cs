using AcmeHR.Application.Attachments;
using AcmeHR.Infrastructure.Attachments;
using AcmeHR.Infrastructure.Boards;
using AcmeHR.Infrastructure.Notifications;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.Extensions.Logging.Abstractions;

namespace AcmeHR.Infrastructure.Tests;

/// <summary>Services put together the way the app does it, except that files are kept in memory.</summary>
public static class TestServices
{
    public static AttachmentService Attachments(ApplicationDbContext dbContext, IFileStorage? files = null) =>
        new(dbContext, files ?? new InMemoryFileStorage(), NullLogger<AttachmentService>.Instance);

    public static BoardTaskService BoardTasks(ApplicationDbContext dbContext, IFileStorage? files = null) =>
        new(dbContext, new NotificationService(dbContext), Attachments(dbContext, files));
}

public sealed class InMemoryFileStorage : IFileStorage
{
    public Dictionary<string, byte[]> Files { get; } = [];

    public Task SaveAsync(string storageKey, byte[] content, string contentType, CancellationToken cancellationToken = default)
    {
        Files[storageKey] = content;
        return Task.CompletedTask;
    }

    public Task<byte[]?> ReadAsync(string storageKey, CancellationToken cancellationToken = default) =>
        Task.FromResult(Files.GetValueOrDefault(storageKey));

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        Files.Remove(storageKey);
        return Task.CompletedTask;
    }
}
