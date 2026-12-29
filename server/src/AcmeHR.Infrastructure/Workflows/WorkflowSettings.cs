namespace AcmeHR.Infrastructure.Workflows;

public class WorkflowSettings
{
    public const string SectionName = "Workflows";

    /// <summary>
    /// Host names or addresses inside the server's own network that a webhook may call. Every employee can
    /// make workflows, so anything in there that isn't listed is off limits to them.
    /// </summary>
    public string[] AllowedInternalHosts { get; set; } = [];
}
