using System.Security.Cryptography;
using System.Text.Json;
using AcmeHR.Application.Attachments;
using AcmeHR.Application.Common;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Common;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AcmeHR.Infrastructure.Attachments;

public class AttachmentService(
    ApplicationDbContext dbContext, IFileStorage fileStorage, ILogger<AttachmentService> logger) : IAttachmentService
{
    private const long MaxFileSizeBytes = 10 * 1024 * 1024;

    // The types that are allowed, with the extension their files are stored under.
    private static readonly Dictionary<string, string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["application/pdf"] = ".pdf",
        ["image/jpeg"] = ".jpg",
        ["image/png"] = ".png",
    };

    public async Task<Result<AttachmentDto>> UploadAsync(
        AttachmentEntityType entityType, Guid entityId, Guid uploaderEmployeeId,
        UploadAttachmentRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Content.Length == 0)
        {
            return Result<AttachmentDto>.Failure("The uploaded file is empty.");
        }

        if (request.Content.Length > MaxFileSizeBytes)
        {
            return Result<AttachmentDto>.Failure("File exceeds the 10MB limit.");
        }

        if (!AllowedContentTypes.TryGetValue(request.ContentType, out var extension))
        {
            return Result<AttachmentDto>.Failure("Only PDF, JPEG, and PNG files are allowed.");
        }

        var uploader = await dbContext.Employees.FindAsync([uploaderEmployeeId], cancellationToken);
        if (uploader is null)
        {
            return Result<AttachmentDto>.Failure("Employee profile not found.");
        }

        var access = await GetAccessAsync(entityType, entityId, uploader, cancellationToken);
        if (access is null)
        {
            return Result<AttachmentDto>.Failure("The record you're attaching a file to could not be found.");
        }

        if (!access.Value.CanUpload)
        {
            return Result<AttachmentDto>.Failure("You are not authorized to attach files to this record.");
        }

        var id = IdFor(entityType, entityId, uploaderEmployeeId, request);
        if (await dbContext.Attachments.FindAsync([id], cancellationToken) is { } earlierAttachment)
        {
            return Result<AttachmentDto>.Success(ToDto(earlierAttachment, uploader.FullName));
        }

        var storedFileName = $"{Guid.NewGuid()}{extension}";
        await fileStorage.SaveAsync(storedFileName, request.Content, request.ContentType, cancellationToken);

        var attachment = new Attachment
        {
            Id = id,
            EntityType = entityType,
            EntityId = entityId,
            FileName = FitFileName(request.FileName),
            StoredFileName = storedFileName,
            ContentType = request.ContentType,
            SizeBytes = request.Content.Length,
            UploadedByEmployeeId = uploaderEmployeeId,
        };

        dbContext.Attachments.Add(attachment);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The same photo may have arrived twice at the same moment. The database keeps only the
            // first one, since they share an id.
            dbContext.ChangeTracker.Clear();
            if (await dbContext.Attachments.FindAsync([id], cancellationToken) is { } otherAttachment)
            {
                return Result<AttachmentDto>.Success(ToDto(otherAttachment, uploader.FullName));
            }

            throw;
        }

        return Result<AttachmentDto>.Success(ToDto(attachment, uploader.FullName));
    }

    // If the reply gets lost, the mobile app can't tell that an incident's photo did arrive, so it sends
    // it again. The same photo gets the same id, so it isn't added twice. On other records, attaching the
    // same file again can be deliberate, for example to go back to an earlier version, so both are kept.
    private static Guid IdFor(
        AttachmentEntityType entityType, Guid entityId, Guid uploaderEmployeeId, UploadAttachmentRequest request)
    {
        if (entityType != AttachmentEntityType.IncidentReport)
        {
            return Guid.NewGuid();
        }

        var contentHash = SHA256.HashData(request.Content);
        var details = new { entityId, uploaderEmployeeId, request.FileName, request.ContentType, contentHash };
        return new Guid(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(details)).AsSpan(0, 16));
    }

    // Shortens a very long name, but keeps the extension, by which a computer knows how to open the file.
    private static string FitFileName(string fileName)
    {
        if (fileName.Length <= Attachment.MaxFileNameLength)
        {
            return fileName;
        }

        var extension = Path.GetExtension(fileName);
        if (extension.Length > 10)
        {
            extension = string.Empty;
        }

        return fileName[..^extension.Length].Shorten(Attachment.MaxFileNameLength - extension.Length) + extension;
    }

    public async Task<Result<IReadOnlyList<AttachmentDto>>> GetForEntityAsync(
        AttachmentEntityType entityType, Guid entityId, Guid requesterId, CancellationToken cancellationToken = default)
    {
        var requester = await dbContext.Employees.FindAsync([requesterId], cancellationToken);
        if (requester is null)
        {
            return Result<IReadOnlyList<AttachmentDto>>.Failure("Employee profile not found.");
        }

        var access = await GetAccessAsync(entityType, entityId, requester, cancellationToken);
        if (access is null)
        {
            return Result<IReadOnlyList<AttachmentDto>>.Failure("Record not found.");
        }

        if (!access.Value.CanView)
        {
            return Result<IReadOnlyList<AttachmentDto>>.Failure("You are not authorized to view attachments on this record.");
        }

        var attachments = await dbContext.Attachments
            .Include(a => a.UploadedByEmployee)
            .Where(a => a.EntityType == entityType && a.EntityId == entityId)
            .OrderByDescending(a => a.UploadedAtUtc)
            .ToListAsync(cancellationToken);

        return Result<IReadOnlyList<AttachmentDto>>.Success(
            attachments.Select(a => ToDto(a, a.UploadedByEmployee!.FullName)).ToList());
    }

    public async Task<Result<AttachmentContentDto>> DownloadAsync(
        Guid attachmentId, Guid requesterId, CancellationToken cancellationToken = default)
    {
        var attachment = await dbContext.Attachments.FindAsync([attachmentId], cancellationToken);
        if (attachment is null)
        {
            return Result<AttachmentContentDto>.Failure("Attachment not found.");
        }

        var requester = await dbContext.Employees.FindAsync([requesterId], cancellationToken);
        if (requester is null)
        {
            return Result<AttachmentContentDto>.Failure("Employee profile not found.");
        }

        var access = await GetAccessAsync(attachment.EntityType, attachment.EntityId, requester, cancellationToken);
        if (access is null || !access.Value.CanView)
        {
            return Result<AttachmentContentDto>.Failure("You are not authorized to view this attachment.");
        }

        var content = await fileStorage.ReadAsync(attachment.StoredFileName, cancellationToken);
        if (content is null)
        {
            return Result<AttachmentContentDto>.Failure("The file could not be found in storage.");
        }

        return Result<AttachmentContentDto>.Success(new AttachmentContentDto(attachment.FileName, attachment.ContentType, content));
    }

    public async Task DeleteForEntityAsync(AttachmentEntityType entityType, Guid entityId)
    {
        var attachments = await dbContext.Attachments
            .Where(a => a.EntityType == entityType && a.EntityId == entityId)
            .ToListAsync();

        dbContext.Attachments.RemoveRange(attachments);
        await dbContext.SaveChangesAsync();

        foreach (var attachment in attachments)
        {
            try
            {
                await fileStorage.DeleteAsync(attachment.StoredFileName);
            }
            catch (Exception ex)
            {
                // The record itself is gone, so whoever deleted it shouldn't be told that this failed.
                logger.LogError(ex, "The file {StoredFileName} of a deleted record could not be deleted.", attachment.StoredFileName);
            }
        }
    }

    private async Task<(bool CanUpload, bool CanView)?> GetAccessAsync(
        AttachmentEntityType entityType, Guid entityId, Employee requester, CancellationToken cancellationToken)
    {
        switch (entityType)
        {
            case AttachmentEntityType.Policy:
                var policyExists = await dbContext.Policies.AnyAsync(p => p.Id == entityId, cancellationToken);
                if (!policyExists) return null;
                // Policies are visible org-wide; only HR (who publishes them) can attach documents.
                return (requester.Role == EmployeeRole.HR, true);

            case AttachmentEntityType.Certificate:
                var certificate = await dbContext.Certificates
                    .FirstOrDefaultAsync(c => c.Id == entityId, cancellationToken);
                if (certificate is null) return null;
                var isCertOwner = certificate.EmployeeId == requester.Id;
                var isCertManager = requester.Role == EmployeeRole.HR;
                return (isCertManager, isCertOwner || isCertManager);

            case AttachmentEntityType.MedicalExamination:
                var exam = await dbContext.MedicalExaminations
                    .FirstOrDefaultAsync(m => m.Id == entityId, cancellationToken);
                if (exam is null) return null;
                var isExamOwner = exam.EmployeeId == requester.Id;
                var isExamManager = requester.Role == EmployeeRole.Medical;
                return (isExamManager, isExamOwner || isExamManager);

            case AttachmentEntityType.IncidentReport:
                var incident = await dbContext.IncidentReports
                    .FirstOrDefaultAsync(i => i.Id == entityId, cancellationToken);
                if (incident is null) return null;
                var isIncidentOwner = incident.EmployeeId == requester.Id;
                var isIncidentReviewer = requester.Role is EmployeeRole.SafetyOfficer or EmployeeRole.HR or EmployeeRole.Executive;
                return (isIncidentOwner || isIncidentReviewer, isIncidentOwner || isIncidentReviewer);

            case AttachmentEntityType.LeaveRequest:
                var leaveRequest = await dbContext.LeaveRequests
                    .FirstOrDefaultAsync(l => l.Id == entityId, cancellationToken);
                if (leaveRequest is null) return null;
                var isLeaveOwner = leaveRequest.EmployeeId == requester.Id;
                var isLeaveReviewer = requester.Role is EmployeeRole.HR or EmployeeRole.Executive
                    || await dbContext.LooksAfterAsync(requester, leaveRequest.EmployeeId, cancellationToken);
                // Only the employee attaches their own medical certificate; owner + reviewers can view it.
                return (isLeaveOwner, isLeaveOwner || isLeaveReviewer);

            case AttachmentEntityType.LegalAppointment:
                var appointment = await dbContext.LegalAppointments
                    .FirstOrDefaultAsync(a => a.Id == entityId, cancellationToken);
                if (appointment is null) return null;
                var isAppointmentOwner = appointment.EmployeeId == requester.Id;
                var isAppointmentManager = requester.Role == EmployeeRole.SafetyOfficer;
                return (isAppointmentOwner || isAppointmentManager, isAppointmentOwner || isAppointmentManager);

            case AttachmentEntityType.WorkShiftSchedule:
                var scheduleDocumentExists = await dbContext.PostedScheduleDocuments.AnyAsync(d => d.Id == entityId, cancellationToken);
                if (!scheduleDocumentExists) return null;
                // Posted schedules are visible org-wide; only HR (who posts them) can attach documents.
                return (requester.Role == EmployeeRole.HR, true);

            case AttachmentEntityType.BoardTask:
                var task = await dbContext.BoardTasks
                    .FirstOrDefaultAsync(t => t.Id == entityId, cancellationToken);
                if (task is null) return null;
                // Everyone on the board can see, edit and complete its tasks, so also add proof of the work.
                var isOnBoard = await dbContext.Boards.AnyAsync(
                    b => b.Id == task.BoardId
                        && (b.OwnerEmployeeId == requester.Id || b.Members.Any(m => m.EmployeeId == requester.Id)),
                    cancellationToken);
                return (isOnBoard, isOnBoard);

            default:
                return null;
        }
    }

    private static AttachmentDto ToDto(Attachment attachment, string uploadedByName) => new(
        attachment.Id,
        attachment.EntityType,
        attachment.EntityId,
        attachment.FileName,
        attachment.ContentType,
        attachment.SizeBytes,
        uploadedByName,
        attachment.UploadedAtUtc);
}
