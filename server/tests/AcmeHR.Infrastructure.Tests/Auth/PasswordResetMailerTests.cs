using System.Net;
using System.Net.Sockets;
using System.Text;
using AcmeHR.Infrastructure.Auth;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace AcmeHR.Infrastructure.Tests.Auth;

public class PasswordResetMailerTests
{
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    private static PasswordResetMailer CreateMailer(EmailSettings settings, ILogger<PasswordResetMailer>? logger = null) =>
        new(Options.Create(settings), logger ?? Mock.Of<ILogger<PasswordResetMailer>>());

    // A mail server that takes a single message, and gives back everything it was sent.
    private static async Task<string> ReceiveOneMessageAsync(TcpListener server)
    {
        using var connection = await server.AcceptTcpClientAsync();
        await using var stream = connection.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        var received = new StringBuilder();

        await writer.WriteLineAsync("220 ready");
        for (var isMessage = false; await reader.ReadLineAsync() is { } line;)
        {
            received.AppendLine(line);
            if (isMessage)
            {
                if (line == ".")
                {
                    isMessage = false;
                    await writer.WriteLineAsync("250 accepted");
                }
            }
            else if (line == "DATA")
            {
                isMessage = true;
                await writer.WriteLineAsync("354 go ahead");
            }
            else if (line == "QUIT")
            {
                await writer.WriteLineAsync("221 bye");
                break;
            }
            else
            {
                await writer.WriteLineAsync("250 ok");
            }
        }

        return received.ToString();
    }

    [Fact]
    public async Task Link_LeadsToTheResetPageWithTheWholeToken()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var message = ReceiveOneMessageAsync(server);
        var mailer = CreateMailer(new EmailSettings
        {
            Host = "127.0.0.1",
            Port = ((IPEndPoint)server.LocalEndpoint).Port,
            UseTls = false,
            From = "hr@example.com",
            PortalUrl = "https://portal.example.com/",
        });

        Assert.True(mailer.CanSend);
        mailer.SendLinkInBackground("o'neil+hr@example.com", "CfDJ8/a+b==");

        var sent = await message.WaitAsync(MaxWait);
        Assert.Contains("MAIL FROM:<hr@example.com>", sent);
        Assert.Contains("RCPT TO:<o'neil+hr@example.com>", sent);
        // Long lines are sent in pieces that end in "=".
        var text = sent.Replace($"={Environment.NewLine}", "").Replace("=3D", "=");
        Assert.Contains(
            "https://portal.example.com/reset-password?email=o%27neil%2Bhr%40example.com&token=CfDJ8%2Fa%2Bb%3D%3D", text);
    }

    // Whoever asked has their answer already, so the log is the only place where this can be seen.
    [Fact]
    public async Task Failure_EndsUpInTheLog()
    {
        using var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        var logged = new TaskCompletionSource<Exception?>();
        var logger = new Mock<ILogger<PasswordResetMailer>>();
        logger.Setup(l => l.Log(
                LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(new InvocationAction(call => logged.TrySetResult((Exception?)call.Arguments[3])));

        CreateMailer(
                new EmailSettings { Host = "127.0.0.1", Port = port, UseTls = false, From = "hr@example.com", PortalUrl = "https://p" },
                logger.Object)
            .SendLinkInBackground("miner@example.com", "token");

        Assert.NotNull(await logged.Task.WaitAsync(MaxWait));
    }

    [Theory]
    [InlineData("", "hr@example.com", "https://portal.example.com")]
    [InlineData("mail.example.com", "", "https://portal.example.com")]
    [InlineData("mail.example.com", "hr@example.com", "")]
    public void WithoutAllSettings_NothingIsPromised(string host, string from, string portalUrl)
    {
        Assert.False(CreateMailer(new EmailSettings { Host = host, From = from, PortalUrl = portalUrl }).CanSend);
    }
}
