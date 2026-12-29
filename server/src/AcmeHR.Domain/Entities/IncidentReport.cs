using AcmeHR.Domain.Enums;

namespace AcmeHR.Domain.Entities;

public class IncidentReport
{
    public Guid Id { get; set; }

    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public IncidentSeverity Severity { get; set; }
    public string Location { get; set; } = string.Empty;
    public DateTime OccurredAtUtc { get; set; }

    public IncidentStatus Status { get; set; } = IncidentStatus.Reported;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Guid? ReviewerId { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }

    // The most recent notes anyone wrote. The full story, step by step, is in ReviewSteps.
    public string? ReviewNotes { get; set; }

    public List<IncidentReviewStep> ReviewSteps { get; set; } = [];
}
