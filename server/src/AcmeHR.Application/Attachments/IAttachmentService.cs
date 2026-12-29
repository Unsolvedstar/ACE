using AcmeHR.Application.Common;
using AcmeHR.Domain.Enums;

namespace AcmeHR.Application.Attachments;

public interface IAttachmentService
{
    Task<Result<AttachmentDto>> UploadAsync(
        AttachmentEntityType entityType, Guid entityId, Guid uploaderEmployeeId,
        UploadAttachmentRequest request, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<AttachmentDto>>> GetForEntityAsync(
        AttachmentEntityType entityType, Guid entityId, Guid requesterId, CancellationToken cancellationToken = default);

    Task<Result<AttachmentContentDto>> DownloadAsync(
        Guid attachmentId, Guid requesterId, CancellationToken cancellationToken = default);

    /// <summary>
    /// For a service that has just deleted a record: nobody can reach its files any more, so they go too.
    /// Doesn't check who is asking.
    /// </summary>
    Task DeleteForEntityAsync(AttachmentEntityType entityType, Guid entityId);
}
