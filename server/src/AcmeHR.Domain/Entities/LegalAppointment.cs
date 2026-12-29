using AcmeHR.Domain.Enums;

namespace AcmeHR.Domain.Entities;

public class LegalAppointment
{
    public Guid Id { get; set; }

    public Guid EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public LegalAppointmentType AppointmentType { get; set; }
    public string AppointedBy { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateOnly ValidFrom { get; set; }
    public DateOnly ValidTo { get; set; }

    public LegalAppointmentStatus Status { get; set; } = LegalAppointmentStatus.Pending;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Guid? ReviewerId { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public string? RejectionReason { get; set; }

    public DateTime? RevokedAtUtc { get; set; }
    public string? RevokedNotes { get; set; }

    /// <summary>
    /// The status to show and count on a given date: an approved appointment is only Active up to and
    /// including its ValidTo date, and Expired after that.
    /// </summary>
    public LegalAppointmentStatus StatusOn(DateOnly date) =>
        Status == LegalAppointmentStatus.Active && ValidTo < date ? LegalAppointmentStatus.Expired : Status;
}
