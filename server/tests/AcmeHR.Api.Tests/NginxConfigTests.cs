using System.Reflection;
using System.Text.RegularExpressions;
using AcmeHR.Api.Controllers;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;

namespace AcmeHR.Api.Tests;

// In Docker, everything that the portal sends goes through nginx first.
public class NginxConfigTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly string NginxConf =
        Regex.Replace(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "nginx.conf")), "#.*", "");

    [Fact]
    public void Nginx_HasTheSameLimitForUploadsAsTheApi()
    {
        IRequestSizeLimitMetadata api = typeof(AttachmentsController)
            .GetMethod(nameof(AttachmentsController.Upload))!
            .GetCustomAttribute<RequestSizeLimitAttribute>()!;

        var nginx = Regex.Match(NginxConf, @"client_max_body_size (\d+)m;");

        Assert.True(nginx.Success, "Without client_max_body_size, nginx refuses everything over 1 MB.");
        Assert.Equal(api.MaxRequestBodySize, long.Parse(nginx.Groups[1].Value) * 1024 * 1024);
    }

    [Fact]
    public void Nginx_PassesOnLiveUpdates()
    {
        var hubs = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<HubMetadata>() is not null)
            .Select(endpoint => endpoint.RoutePattern.RawText);

        var location = Regex.Match(NginxConf, @"location /hubs/ \{.*?\}", RegexOptions.Singleline).Value;

        Assert.NotEmpty(hubs);
        Assert.All(hubs, path => Assert.StartsWith("/hubs/", path));
        Assert.Matches("proxy_pass http://[^/]+/hubs/;", location);
        // Without these, nginx doesn't pass on WebSockets.
        Assert.Contains("proxy_http_version 1.1;", location);
        Assert.Contains("proxy_set_header Upgrade $http_upgrade;", location);
        Assert.Contains("proxy_set_header Connection \"upgrade\";", location);
    }
}
