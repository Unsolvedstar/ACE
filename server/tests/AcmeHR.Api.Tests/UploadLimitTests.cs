using System.Reflection;
using System.Text.RegularExpressions;
using AcmeHR.Api.Controllers;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;

namespace AcmeHR.Api.Tests;

public class UploadLimitTests
{
    // In Docker, everything that the portal uploads goes through nginx first.
    [Fact]
    public void Nginx_HasTheSameLimitForUploadsAsTheApi()
    {
        IRequestSizeLimitMetadata api = typeof(AttachmentsController)
            .GetMethod(nameof(AttachmentsController.Upload))!
            .GetCustomAttribute<RequestSizeLimitAttribute>()!;

        var nginxConf = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "nginx.conf"));
        var nginx = Regex.Match(nginxConf, @"^\s*client_max_body_size (\d+)m;", RegexOptions.Multiline);

        Assert.True(nginx.Success, "Without client_max_body_size, nginx refuses everything over 1 MB.");
        Assert.Equal(api.MaxRequestBodySize, long.Parse(nginx.Groups[1].Value) * 1024 * 1024);
    }
}
