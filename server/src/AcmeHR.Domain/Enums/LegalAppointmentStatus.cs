namespace AcmeHR.Domain.Enums;

public enum LegalAppointmentStatus
{
    Pending = 0,
    Active = 1,
    Rejected = 2,
    Revoked = 3,

    // Never stored — LegalAppointment.StatusOn derives it from ValidTo, so an appointment lapses on
    // the right day without anything having to run.
    Expired = 4
}
