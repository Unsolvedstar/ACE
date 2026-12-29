using System.Net;
using System.Net.Http.Json;

namespace AcmeHR.Api.Tests;

public class RateLimitingTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    private static async Task<List<HttpStatusCode>> SendAsync(HttpClient client, string path, object body, int times)
    {
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < times; i++)
        {
            statuses.Add((await client.PostAsJsonAsync(path, body)).StatusCode);
        }

        return statuses;
    }

    // Everyone at a site can have the same address, so this has to leave room for a whole shift.
    [Theory]
    [InlineData("/api/auth/login", 60)]
    [InlineData("/api/auth/forgot-password", 10)]
    public async Task AuthEndpoint_Returns429AfterExceedingLimit(string path, int limit)
    {
        var client = factory.CreateClient();

        var statuses = await SendAsync(client, path, new { email = "ratelimit@example.com", password = "whatever" }, limit + 1);

        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, statuses.Take(limit));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses.Last());
    }

    // The apps do this by themselves. Refusing it would sign people out, or leave them signed in.
    [Theory]
    [InlineData("/api/auth/refresh", HttpStatusCode.Unauthorized)]
    [InlineData("/api/auth/logout", HttpStatusCode.OK)]
    public async Task RenewingAndSigningOut_AreNeverLimited(string path, HttpStatusCode expected)
    {
        var client = factory.CreateClient();

        var statuses = await SendAsync(client, path, new { refreshToken = "unknown" }, 70);

        Assert.All(statuses, status => Assert.Equal(expected, status));
    }

    // Behind a proxy, every request comes from the proxy's own address.
    [Fact]
    public async Task Limit_IsPerPersonBehindAProxy()
    {
        var client = factory.CreateClient();
        async Task<HttpStatusCode> SignInFromAsync(string forwardedFor)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = JsonContent.Create(new { email = "ratelimit@example.com", password = "whatever" }),
                Headers = { { "X-Forwarded-For", forwardedFor } },
            };
            return (await client.SendAsync(request)).StatusCode;
        }

        for (var i = 0; i < 60; i++)
        {
            // What someone makes up themselves comes first, and must not count.
            Assert.Equal(HttpStatusCode.Unauthorized, await SignInFromAsync($"198.51.100.{i}, 203.0.113.7, 10.0.0.4"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await SignInFromAsync("198.51.100.99, 203.0.113.7, 10.0.0.4"));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInFromAsync("203.0.113.8, 10.0.0.4"));
    }
}
