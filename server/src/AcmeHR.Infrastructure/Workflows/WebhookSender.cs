using System.Net;
using System.Net.Sockets;
using System.Text;
using AcmeHR.Application.Common;
using AcmeHR.Application.Workflows;

namespace AcmeHR.Infrastructure.Workflows;

// No BaseAddress (unlike the AI providers' typed clients) since the target URL is per-node
// config, not fixed. Never throws - a webhook failure should fail its workflow step gracefully,
// not crash the executor.
public class WebhookSender(HttpClient httpClient) : IWebhookSender
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Checks the address at the moment of connecting, so that it doesn't matter whether it was given
    /// directly, by a name that points to it, or by an answer that says to look somewhere else.
    /// </summary>
    internal static SocketsHttpHandler CreateHandler(WorkflowSettings settings) => new()
    {
        ConnectCallback = async (context, cancellationToken) =>
        {
            var host = context.DnsEndPoint.Host;
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
            if (!settings.AllowedInternalHosts.Contains(host, StringComparer.OrdinalIgnoreCase))
            {
                addresses = Array.FindAll(addresses, IsPublic);
            }

            if (addresses.Length == 0)
            {
                throw new HttpRequestException(
                    $"{host} is inside the server's own network. An administrator has to allow it first (Workflows:AllowedInternalHosts).");
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return !(IPAddress.IsLoopback(address) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal
                || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal || address.IsIPv6Multicast);
        }

        var bytes = address.GetAddressBytes();
        return bytes[0] switch
        {
            0 or 10 or 127 or >= 224 => false,
            100 => bytes[1] is < 64 or > 127,
            169 => bytes[1] != 254,
            172 => bytes[1] is < 16 or > 31,
            192 => bytes[1] != 168,
            _ => true,
        };
    }

    public async Task<Result<WebhookCallResult>> SendAsync(
        string url, IReadOnlyDictionary<string, string>? headers, string jsonPayload, CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json"),
            };

            if (headers is not null)
            {
                foreach (var (key, value) in headers)
                {
                    if (!request.Headers.TryAddWithoutValidation(key, value))
                    {
                        request.Content.Headers.TryAddWithoutValidation(key, value);
                    }
                }
            }

            // Nobody looks at what else is in the answer, and it could be of any size.
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            return response.IsSuccessStatusCode
                ? Result<WebhookCallResult>.Success(new WebhookCallResult((int)response.StatusCode))
                : Result<WebhookCallResult>.Failure($"Webhook returned {(int)response.StatusCode} {response.ReasonPhrase}.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result<WebhookCallResult>.Failure($"The webhook didn't answer within {Timeout.TotalSeconds:0} seconds.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result<WebhookCallResult>.Failure($"Webhook call failed: {ex.Message}");
        }
    }
}
