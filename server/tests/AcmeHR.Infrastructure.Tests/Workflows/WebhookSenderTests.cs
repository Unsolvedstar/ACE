using System.Net;
using System.Net.Sockets;
using System.Text;
using AcmeHR.Application.Workflows;
using AcmeHR.Infrastructure.Workflows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AcmeHR.Infrastructure.Tests.Workflows;

// Every employee can make workflows, so a webhook must not be a way into the server's own network.
public sealed class WebhookSenderTests : IDisposable
{
    private readonly TcpListener _server = new(IPAddress.Loopback, 0);
    private readonly List<string> _requests = [];

    public WebhookSenderTests() => _server.Start();

    public void Dispose() => _server.Dispose();

    private int Port => ((IPEndPoint)_server.LocalEndpoint).Port;

    private static WebhookSender CreateSender(TimeSpan? timeout = null, params string[] allowedInternalHosts) =>
        new(new HttpClient(WebhookSender.CreateHandler(new WorkflowSettings { AllowedInternalHosts = allowedInternalHosts }))
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(30),
        });

    private static Task<Application.Common.Result<WebhookCallResult>> SendAsync(IWebhookSender sender, string url) =>
        sender.SendAsync(url, null, """{"hello":"there"}""");

    // Gives each request the next answer, and keeps the connections open until the test is over.
    private async Task AnswerAsync(params string[] answers)
    {
        foreach (var answer in answers)
        {
            var connection = await _server.AcceptTcpClientAsync();
            var stream = connection.GetStream();
            var request = new byte[4096];
            var length = await stream.ReadAsync(request);
            _requests.Add(Encoding.ASCII.GetString(request, 0, length));
            await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
        }
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("172.15.0.1", true)]
    [InlineData("172.32.0.1", true)]
    [InlineData("100.63.0.1", true)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)] // Where cloud servers can read their own passwords.
    [InlineData("100.64.0.1", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::1", false)]
    [InlineData("::", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    public void IsPublic_KnowsTheAddressesOfPrivateNetworks(string address, bool expected)
    {
        Assert.Equal(expected, WebhookSender.IsPublic(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public async Task InternalAddress_IsRefusedWithoutConnecting(string host)
    {
        var result = await SendAsync(CreateSender(), $"http://{host}:{Port}/admin");

        Assert.StartsWith(
            $"Webhook call failed: {host} is inside the server's own network. "
                + "An administrator has to allow it first (Workflows:AllowedInternalHosts).",
            result.Error);
        Assert.False(_server.Pending());
    }

    [Fact]
    public async Task InternalAddress_IsRefusedByTheAppItself()
    {
        using var services = new ServiceCollection().AddInfrastructure(new ConfigurationBuilder().Build()).BuildServiceProvider();

        var result = await SendAsync(services.GetRequiredService<IWebhookSender>(), $"http://127.0.0.1:{Port}/admin");

        Assert.Contains("127.0.0.1 is inside the server's own network.", result.Error);
        Assert.False(_server.Pending());
    }

    [Fact]
    public async Task InternalAddress_ThatIsAllowed_IsCalled()
    {
        var answering = AnswerAsync("HTTP/1.1 204 No Content\r\n\r\n");

        var result = await SendAsync(CreateSender(null, "127.0.0.1"), $"http://127.0.0.1:{Port}/hook");

        Assert.Equal(204, result.Value?.StatusCode);
        await answering;
        Assert.StartsWith("POST /hook HTTP/1.1", Assert.Single(_requests));
    }

    [Fact]
    public async Task Redirect_ToAnInternalAddress_IsNotFollowed()
    {
        var answering = AnswerAsync($"HTTP/1.1 307 Temporary Redirect\r\nLocation: http://localhost:{Port}/admin\r\nContent-Length: 0\r\n\r\n");

        var result = await SendAsync(CreateSender(null, "127.0.0.1"), $"http://127.0.0.1:{Port}/hook");

        Assert.Contains("localhost is inside the server's own network.", result.Error);
        await answering;
    }

    // It could be of any size, and nobody looks at it.
    [Fact]
    public async Task RestOfTheAnswer_IsNotWaitedFor()
    {
        var answering = AnswerAsync("HTTP/1.1 200 OK\r\nContent-Length: 1000000000\r\n\r\n");

        var result = await SendAsync(CreateSender(null, "127.0.0.1"), $"http://127.0.0.1:{Port}/hook").WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(200, result.Value?.StatusCode);
        await answering;
    }

    [Fact]
    public async Task ServerThatDoesNotAnswer_IsNamedAsSuch()
    {
        var result = await SendAsync(CreateSender(TimeSpan.FromMilliseconds(200), "127.0.0.1"), $"http://127.0.0.1:{Port}/hook");

        Assert.Equal("The webhook didn't answer within 15 seconds.", result.Error);
    }
}
