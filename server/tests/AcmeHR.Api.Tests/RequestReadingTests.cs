using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AcmeHR.Api.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AcmeHR.Api.Tests;

public class RequestReadingTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    // The database only takes times in UTC, and answered any other with an error.
    [Theory]
    [InlineData("2026-12-29T08:00:00Z", "2026-12-29T08:00:00Z")]
    [InlineData("2026-12-29T08:00:00+02:00", "2026-12-29T06:00:00Z")]
    [InlineData("2026-12-29T01:00:00+02:00", "2026-12-28T23:00:00Z")]
    [InlineData("2026-12-29T08:00:00", "2026-12-29T08:00:00Z")]
    public void Times_AreConvertedToUtc(string sent, string expected)
    {
        var options = new JsonSerializerOptions { Converters = { new UtcDateTimeConverter() } };

        var time = JsonSerializer.Deserialize<DateTime>($"\"{sent}\"", options);
        var optional = JsonSerializer.Deserialize<DateTime?>($"\"{sent}\"", options);

        Assert.Equal(DateTimeKind.Utc, time.Kind);
        Assert.Equal(DateTime.Parse(expected).ToUniversalTime(), time);
        Assert.Equal(time, optional);
        Assert.Equal(DateTimeKind.Utc, optional!.Value.Kind);
        Assert.Equal($"\"{expected}\"", JsonSerializer.Serialize(time, options));
    }

    [Fact]
    public void TimesInRequests_AreReadThatWay()
    {
        var options = factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;

        var time = JsonSerializer.Deserialize<DateTime>("\"2026-12-29T08:00:00+02:00\"", options);

        Assert.Equal((new DateTime(2026, 12, 29, 6, 0, 0), DateTimeKind.Utc), (time, time.Kind));
    }

    // It used to say "The JSON value could not be converted to System.Guid. Path: $.siteId | LineNumber: 0 | ...".
    [Theory]
    [InlineData("""{ "email": "a@example.com", "siteId": "" }""", "$.siteId", "Please check the site: it isn't filled in correctly.")]
    [InlineData("""{ "email": 5 }""", "$.email", "Please check the email: it isn't filled in correctly.")]
    [InlineData("not json", "$", "The request could not be read.")]
    public async Task FieldThatCannotBeRead_IsNamedInPlainWords(string json, string path, string expected)
    {
        var response = await factory.CreateClient().PostAsync(
            "/api/auth/register", new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = Assert.Single((await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors);
        Assert.StartsWith(path, error.Key);
        Assert.Equal([expected], error.Value);
    }

    [Theory]
    [InlineData("$.dueDate", "due date")]
    [InlineData("$.occurredAtUtc", "occurred")]
    [InlineData("$.items[2].score", "score")]
    [InlineData("$.initialMemberEmployeeIds[0]", "initial member employee")]
    [InlineData("$.checkpoint1Date", "checkpoint1 date")]
    public void FieldNames_ReadLikeWords(string path, string expected)
    {
        var context = new ActionContext { HttpContext = new DefaultHttpContext() };
        context.ModelState.AddModelError(path, "The JSON value could not be converted to System.DateOnly.");
        context.ModelState.AddModelError("request", "The request field is required.");

        var problem = (ValidationProblemDetails)((BadRequestObjectResult)UnreadableRequest.ToResponse(context)).Value!;

        Assert.Equal([$"Please check the {expected}: it isn't filled in correctly."], Assert.Single(problem.Errors).Value);
    }

    // Behind a proxy, requests arrive over plain HTTP even when people use HTTPS.
    [Theory]
    [InlineData("https", true)]
    [InlineData("http", false)]
    public async Task BehindAProxy_BrowsersAreToldToStayOnHttps(string usedByVisitor, bool expected)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "http://hr.example.com/healthz")
        {
            Headers = { { "X-Forwarded-For", "203.0.113.7" }, { "X-Forwarded-Proto", usedByVisitor } },
        };

        var response = await factory.CreateClient().SendAsync(request);

        Assert.Equal(expected, response.Headers.Contains("Strict-Transport-Security"));
    }
}
