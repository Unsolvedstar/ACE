namespace AcmeHR.Infrastructure.Auth;

public class EmailSettings
{
    public const string SectionName = "Email";

    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool UseTls { get; set; } = true;

    /// <summary>Only for a mail server that asks for a user name and password.</summary>
    public string? User { get; set; }
    public string? Password { get; set; }

    /// <summary>The address that emails come from.</summary>
    public string From { get; set; } = string.Empty;

    /// <summary>
    /// Where people open the web portal, such as https://hr.example.com. Never taken from a request: whoever
    /// sends it could then have a link sent to someone else that leads to their own server.
    /// </summary>
    public string PortalUrl { get; set; } = string.Empty;
}
