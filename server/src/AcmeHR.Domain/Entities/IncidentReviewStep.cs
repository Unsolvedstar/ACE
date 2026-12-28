using AcmeHR.Domain.Enums;

namespace AcmeHR.Domain.Entities;

/// <summary>
/// One move of an incident through the review queue. Rows are only ever added, so what was written
/// when the investigation started is still there after the incident is closed.
/// </summary>
public class IncidentReviewStep
{
    public Guid Id { get; set; }

    public Guid IncidentReportId { get; set; }
    public IncidentReport? IncidentReport { get; set; }

    // The status this step moved the incident to.
    public IncidentStatus Status { get; set; }

    // Unconstrained scalar (no FK/navigation), like IncidentReport.ReviewerId — resolved
    // manually in the service.
    public Guid ReviewerId { get; set; }
    public DateTime ReviewedAtUtc { get; set; }
    public string? Notes { get; set; }
}
