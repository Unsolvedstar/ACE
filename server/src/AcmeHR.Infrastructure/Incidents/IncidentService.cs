using AcmeHR.Application.Common;
using AcmeHR.Application.Incidents;
using AcmeHR.Application.Notifications;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Incidents;

public class IncidentService(ApplicationDbContext dbContext, INotificationService notificationService) : IIncidentService
{
    // Matches the Notifications.Message column. A long title, location and name can add up to more.
    private const int MaxAlertLength = 500;

    public async Task<Result<IncidentReportDto>> SubmitAsync(
        Guid reporterEmployeeId, SubmitIncidentReportRequest request, CancellationToken cancellationToken = default)
    {
        var reporter = await dbContext.Employees.FindAsync([reporterEmployeeId], cancellationToken);
        if (reporter is null)
        {
            return Result<IncidentReportDto>.Failure("Employee profile not found.");
        }

        var entity = new IncidentReport
        {
            Id = Guid.NewGuid(),
            EmployeeId = reporterEmployeeId,
            Title = request.Title,
            Description = request.Description,
            Severity = request.Severity,
            Location = request.Location,
            OccurredAtUtc = request.OccurredAtUtc,
        };

        dbContext.IncidentReports.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        await AlertAboutNewIncidentAsync(entity, reporter);

        return Result<IncidentReportDto>.Success(ToDto(entity, reporter.FullName, []));
    }

    public async Task<IReadOnlyList<IncidentReportDto>> GetMyIncidentsAsync(
        Guid employeeId, CancellationToken cancellationToken = default)
    {
        var entities = await dbContext.IncidentReports
            .Include(i => i.Employee)
            .Include(i => i.ReviewSteps)
            .Where(i => i.EmployeeId == employeeId)
            .OrderByDescending(i => i.OccurredAtUtc)
            .ToListAsync(cancellationToken);

        return await ToDtosAsync(entities, cancellationToken);
    }

    public async Task<IReadOnlyList<IncidentReportDto>> GetAllIncidentsAsync(CancellationToken cancellationToken = default)
    {
        var entities = await dbContext.IncidentReports
            .Include(i => i.Employee)
            .Include(i => i.ReviewSteps)
            .ToListAsync(cancellationToken);

        // Reported/UnderInvestigation (still actionable) surface before Closed ones, most
        // recent first within each group. Sorted here because the database stores the status as
        // text, so it would sort alphabetically and put Closed first.
        var ordered = entities
            .OrderBy(i => i.Status)
            .ThenByDescending(i => i.OccurredAtUtc)
            .ToList();

        return await ToDtosAsync(ordered, cancellationToken);
    }

    public async Task<Result<IncidentReportDto>> UpdateStatusAsync(
        Guid incidentId, Guid reviewerId, UpdateIncidentStatusRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await dbContext.IncidentReports
            .Include(i => i.Employee)
            .Include(i => i.ReviewSteps)
            .FirstOrDefaultAsync(i => i.Id == incidentId, cancellationToken);

        if (entity is null)
        {
            return Result<IncidentReportDto>.Failure("Incident report not found.");
        }

        // Status transitions must move strictly forward (Reported -> UnderInvestigation ->
        // Closed) - no reopening a closed incident and no repeating the current status -
        // but skipping straight to Closed from Reported is fine.
        if (request.Status <= entity.Status)
        {
            return Result<IncidentReportDto>.Failure(
                $"Cannot move an incident from {entity.Status} back to or repeat {request.Status}.");
        }

        var now = DateTime.UtcNow;
        var notes = string.IsNullOrWhiteSpace(request.ReviewNotes) ? null : request.ReviewNotes;

        entity.Status = request.Status;
        entity.ReviewerId = reviewerId;
        entity.ReviewedAtUtc = now;
        // Leaving the box empty means "nothing to add", never "erase what was found earlier".
        entity.ReviewNotes = notes ?? entity.ReviewNotes;

        dbContext.IncidentReviewSteps.Add(new IncidentReviewStep
        {
            Id = Guid.NewGuid(),
            IncidentReportId = entity.Id,
            Status = request.Status,
            ReviewerId = reviewerId,
            ReviewedAtUtc = now,
            Notes = notes,
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        await notificationService.CreateAsync(
            entity.EmployeeId,
            $"Your incident report \"{entity.Title}\" is now {IncidentStatusLabel(entity.Status)}.",
            "/incidents",
            cancellationToken);

        return Result<IncidentReportDto>.Success((await ToDtosAsync([entity], cancellationToken)).Single());
    }

    // The report is already saved by now, so this deliberately doesn't take the request's
    // cancellation token: a phone losing signal while it waits for the reply must not stop
    // the alerts for a report that did get through.
    private async Task AlertAboutNewIncidentAsync(IncidentReport incident, Employee reporter)
    {
        var isSerious = incident.Severity is IncidentSeverity.High or IncidentSeverity.Critical;
        var message = Shorten(
            $"{incident.Severity} incident reported by {reporter.FullName}: \"{incident.Title}\" at {incident.Location}.");

        var reviewerIds = await dbContext.Employees
            .Where(e => e.IsActive && e.Id != reporter.Id
                && (e.Role == EmployeeRole.SafetyOfficer || (isSerious && e.Role == EmployeeRole.HR)))
            .Select(e => e.Id)
            .ToListAsync();

        await notificationService.CreateForManyAsync(reviewerIds, message, "/incidents");

        // A line manager can't open the review queue, so their alert has no link to follow and has
        // to say everything itself.
        if (isSerious
            && reporter.ManagerId is { } managerId
            && !reviewerIds.Contains(managerId)
            && await dbContext.Employees.AnyAsync(e => e.Id == managerId && e.IsActive))
        {
            await notificationService.CreateAsync(managerId, message, link: null);
        }
    }

    private static string Shorten(string message)
    {
        if (message.Length <= MaxAlertLength)
        {
            return message;
        }

        // Never cut an emoji or other two-part character in half: the database would refuse the text.
        var end = MaxAlertLength - 1;
        return message[..(char.IsHighSurrogate(message[end - 1]) ? end - 1 : end)] + "…";
    }

    private static string IncidentStatusLabel(IncidentStatus status) => status switch
    {
        IncidentStatus.UnderInvestigation => "under investigation",
        IncidentStatus.Closed => "closed",
        _ => status.ToString(),
    };

    private async Task<IReadOnlyList<IncidentReportDto>> ToDtosAsync(
        IReadOnlyList<IncidentReport> entities, CancellationToken cancellationToken)
    {
        var reviewerIds = entities.SelectMany(i => i.ReviewSteps).Select(s => s.ReviewerId).Distinct().ToList();
        var reviewerNames = (await dbContext.Employees
            .Where(e => reviewerIds.Contains(e.Id))
            .Select(e => new { e.Id, e.FirstName, e.LastName })
            .ToListAsync(cancellationToken))
            .ToDictionary(e => e.Id, e => $"{e.FirstName} {e.LastName}".Trim());

        return entities
            .Select(i => ToDto(
                i,
                i.Employee!.FullName,
                i.ReviewSteps
                    .OrderBy(s => s.ReviewedAtUtc)
                    .Select(s => new IncidentReviewStepDto(
                        s.Status, reviewerNames.GetValueOrDefault(s.ReviewerId, "Unknown"), s.ReviewedAtUtc, s.Notes))
                    .ToList()))
            .ToList();
    }

    private static IncidentReportDto ToDto(
        IncidentReport entity, string employeeName, IReadOnlyList<IncidentReviewStepDto> reviewHistory) => new(
        entity.Id,
        entity.EmployeeId,
        employeeName,
        entity.Title,
        entity.Description,
        entity.Severity,
        entity.Location,
        entity.OccurredAtUtc,
        entity.Status,
        entity.CreatedAtUtc,
        entity.ReviewedAtUtc,
        entity.ReviewNotes,
        reviewHistory);
}
