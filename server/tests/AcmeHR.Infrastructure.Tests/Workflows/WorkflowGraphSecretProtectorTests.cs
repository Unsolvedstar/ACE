using System.Text.Json.Nodes;
using AcmeHR.Infrastructure.Workflows;
using Microsoft.AspNetCore.DataProtection;

namespace AcmeHR.Infrastructure.Tests.Workflows;

public class WorkflowGraphSecretProtectorTests
{
    private const string Graph = """
        {"nodes":[{"id":"w","type":"webhook","data":{"url":"https://example.com/secret","headers":{"Authorization":"Bearer 123"}}}],"edges":[]}
        """;

    private static (string? Url, string? Header) Read(string graph)
    {
        var data = JsonNode.Parse(graph)!["nodes"]![0]!["data"]!;
        return ((string?)data["url"], (string?)data["headers"]!["Authorization"]);
    }

    [Fact]
    public void Protected_CanOnlyBeReadAfterUnprotecting()
    {
        var protector = new WorkflowGraphSecretProtector(new EphemeralDataProtectionProvider());

        var stored = protector.Protect(Graph);

        Assert.DoesNotContain("example.com", stored);
        Assert.DoesNotContain("Bearer", stored);
        Assert.Equal(("https://example.com/secret", "Bearer 123"), Read(protector.Unprotect(stored)));
    }

    // They used to show up as a long row of letters. Saving the workflow then protected that once more.
    [Fact]
    public void ProtectedWithAKeyThatIsGone_BecomesEmptySoThatPeopleSeeWhatToEnterAgain()
    {
        var stored = new WorkflowGraphSecretProtector(new EphemeralDataProtectionProvider()).Protect(Graph);

        var afterwards = new WorkflowGraphSecretProtector(new EphemeralDataProtectionProvider()).Unprotect(stored);

        Assert.Equal(("", ""), Read(afterwards));
    }

    [Fact]
    public void NeverProtected_StaysAsItIs()
    {
        Assert.Equal(
            ("https://example.com/secret", "Bearer 123"),
            Read(new WorkflowGraphSecretProtector(new EphemeralDataProtectionProvider()).Unprotect(Graph)));
    }
}
