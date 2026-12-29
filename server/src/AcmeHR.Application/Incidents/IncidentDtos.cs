using AcmeHR.Domain.Enums;

namespace AcmeHR.Application.Incidents;

public record SubmitIncidentReportRequest(
    string Title,
    string Description,
    IncidentSeverity Severity,
    string Location,
    DateTime OccurredAtUtc);

public record UpdateIncidentStatusRequest(IncidentStatus Status, string? ReviewNotes);

public record IncidentReviewStepDto(
    IncidentStatus Status,
    string ReviewerName,
    DateTime ReviewedAtUtc,
    string? Notes);

public record IncidentReportDto(
    Guid Id,
    Guid EmployeeId,
    string EmployeeName,
    string Title,
    string Description,
    IncidentSeverity Severity,
    string Location,
    DateTime OccurredAtUtc,
    IncidentStatus Status,
    DateTime CreatedAtUtc,
    DateTime? ReviewedAtUtc,
    string? ReviewNotes,
    IReadOnlyList<IncidentReviewStepDto> ReviewHistory);
