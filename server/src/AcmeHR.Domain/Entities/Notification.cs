namespace AcmeHR.Domain.Entities;

public class Notification
{
    public const int MaxMessageLength = 500;
    public const int MaxLinkLength = 200;

    public Guid Id { get; set; }

    public Guid RecipientEmployeeId { get; set; }
    public Employee? RecipientEmployee { get; set; }

    public string Message { get; set; } = string.Empty;
    public string? Link { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
