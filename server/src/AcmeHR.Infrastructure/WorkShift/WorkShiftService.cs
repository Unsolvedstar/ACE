using AcmeHR.Application.Common;
using AcmeHR.Application.Notifications;
using AcmeHR.Application.WorkShift;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Common;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.WorkShift;

public class WorkShiftService(ApplicationDbContext dbContext, INotificationService notificationService) : IWorkShiftService
{
    public async Task<Result<ShiftChangeRequestDto>> SubmitAsync(
        Guid employeeId, SubmitShiftChangeRequest request, CancellationToken cancellationToken = default)
    {
        var employee = await dbContext.Employees.FindAsync([employeeId], cancellationToken);
        if (employee is null)
        {
            return Result<ShiftChangeRequestDto>.Failure("Employee profile not found.");
        }

        var entity = new ShiftChangeRequest
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            RequestedShiftDate = request.RequestedShiftDate,
            RequestedShiftType = request.RequestedShiftType,
            Reason = request.Reason,
            Comments = request.Comments,
        };

        dbContext.ShiftChangeRequests.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return Result<ShiftChangeRequestDto>.Success(ToDto(entity, employee.FullName));
    }

    public async Task<IReadOnlyList<ShiftChangeRequestDto>> GetMyRequestsAsync(
        Guid employeeId, CancellationToken cancellationToken = default)
    {
        var entities = await dbContext.ShiftChangeRequests
            .Include(r => r.Employee)
            .Where(r => r.EmployeeId == employeeId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        return entities.Select(r => ToDto(r, r.Employee!.FullName)).ToList();
    }

    public async Task<IReadOnlyList<ShiftChangeRequestDto>> GetPendingLineManagerApprovalsAsync(
        Guid reviewerId, CancellationToken cancellationToken = default)
    {
        var reviewer = await dbContext.Employees.FindAsync([reviewerId], cancellationToken);
        if (reviewer is null)
        {
            return [];
        }

        // Their own request is listed too, so that they can see that it's waiting for someone else.
        var lookedAfter = dbContext.EmployeesLookedAfterBy(reviewer);
        var entities = await dbContext.ShiftChangeRequests
            .Include(r => r.Employee)
            .Where(r => r.Status == ShiftRequestStatus.PendingLineManagerApproval
                && (r.EmployeeId == reviewerId || lookedAfter.Contains(r.EmployeeId)))
            .OrderBy(r => r.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        // Direct reports surface first; the other requests from their site follow.
        return entities
            .Select(r => ToDto(r, r.Employee!.FullName, r.Employee.ManagerId == reviewerId))
            .OrderByDescending(dto => dto.IsDirectReport)
            .ToList();
    }

    public async Task<IReadOnlyList<ShiftChangeRequestDto>> GetPendingHRApprovalsAsync(
        CancellationToken cancellationToken = default)
    {
        var entities = await dbContext.ShiftChangeRequests
            .Include(r => r.Employee)
            .Where(r => r.Status == ShiftRequestStatus.PendingHRApproval)
            .OrderBy(r => r.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        return entities.Select(r => ToDto(r, r.Employee!.FullName)).ToList();
    }

    public async Task<Result<ShiftChangeRequestDto>> LineManagerReviewAsync(
        Guid requestId, Guid reviewerId, ReviewShiftChangeRequest review, CancellationToken cancellationToken = default)
    {
        var entity = await dbContext.ShiftChangeRequests
            .Include(r => r.Employee)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

        if (entity is null)
        {
            return Result<ShiftChangeRequestDto>.Failure("Shift change request not found.");
        }

        if (entity.Status != ShiftRequestStatus.PendingLineManagerApproval)
        {
            return Result<ShiftChangeRequestDto>.Failure("This request is no longer awaiting line manager approval.");
        }

        if (entity.EmployeeId == reviewerId)
        {
            return Result<ShiftChangeRequestDto>.Failure("You cannot review your own shift change request.");
        }

        var reviewer = await dbContext.Employees.FindAsync([reviewerId], cancellationToken);
        if (reviewer is null || !await dbContext.LooksAfterAsync(reviewer, entity.EmployeeId, cancellationToken))
        {
            return Result<ShiftChangeRequestDto>.Failure("Only a line manager of this employee's own site can review this request.");
        }

        entity.LineManagerReviewerId = reviewerId;
        entity.LineManagerReviewedAtUtc = DateTime.UtcNow;
        entity.Status = review.Approve ? ShiftRequestStatus.PendingHRApproval : ShiftRequestStatus.Rejected;
        entity.RejectionReason = review.Approve ? null : review.RejectionReason;

        await dbContext.SaveChangesAsync(cancellationToken);

        await notificationService.CreateAsync(
            entity.EmployeeId,
            review.Approve
                ? $"Your shift change request for {entity.RequestedShiftDate:d MMM} was approved by your Line Manager and is now awaiting HR approval."
                : $"Your shift change request for {entity.RequestedShiftDate:d MMM} was rejected by your Line Manager.",
            "/work-shift",
            cancellationToken);

        return Result<ShiftChangeRequestDto>.Success(ToDto(entity, entity.Employee!.FullName));
    }

    public async Task<Result<ShiftChangeRequestDto>> HRReviewAsync(
        Guid requestId, Guid reviewerId, ReviewShiftChangeRequest review, CancellationToken cancellationToken = default)
    {
        var entity = await dbContext.ShiftChangeRequests
            .Include(r => r.Employee)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

        if (entity is null)
        {
            return Result<ShiftChangeRequestDto>.Failure("Shift change request not found.");
        }

        if (entity.Status != ShiftRequestStatus.PendingHRApproval)
        {
            return Result<ShiftChangeRequestDto>.Failure("This request is no longer awaiting HR approval.");
        }

        if (entity.EmployeeId == reviewerId)
        {
            return Result<ShiftChangeRequestDto>.Failure("You cannot review your own shift change request.");
        }

        entity.HRReviewerId = reviewerId;
        entity.HRReviewedAtUtc = DateTime.UtcNow;
        entity.Status = review.Approve ? ShiftRequestStatus.Approved : ShiftRequestStatus.Rejected;
        entity.RejectionReason = review.Approve ? null : review.RejectionReason;

        await dbContext.SaveChangesAsync(cancellationToken);

        await notificationService.CreateAsync(
            entity.EmployeeId,
            review.Approve
                ? $"Your shift change request for {entity.RequestedShiftDate:d MMM} was fully approved."
                : $"Your shift change request for {entity.RequestedShiftDate:d MMM} was rejected by HR.",
            "/work-shift",
            cancellationToken);

        return Result<ShiftChangeRequestDto>.Success(ToDto(entity, entity.Employee!.FullName));
    }

    private static ShiftChangeRequestDto ToDto(ShiftChangeRequest entity, string employeeName, bool isDirectReport = false) => new(
        entity.Id,
        entity.EmployeeId,
        employeeName,
        entity.RequestedShiftDate,
        entity.RequestedShiftType,
        entity.Reason,
        entity.Comments,
        entity.Status,
        entity.CreatedAtUtc,
        entity.LineManagerReviewedAtUtc,
        entity.HRReviewedAtUtc,
        entity.RejectionReason,
        isDirectReport);
}
