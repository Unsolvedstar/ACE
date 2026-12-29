using System.Text.Json;
using AcmeHR.Api.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace AcmeHR.Api.Tests;

public class ConflictTests
{
    private static DbUpdateException RefusedByTheDatabase(string sqlState) =>
        new("Could not save.", new PostgresException("refused", "ERROR", "ERROR", sqlState));

    public static TheoryData<Exception, string> Conflicts() => new()
    {
        { new DbUpdateConcurrencyException(), "Someone else changed this at the same moment. Please refresh and try again." },
        { RefusedByTheDatabase(PostgresErrorCodes.UniqueViolation), "This has already been saved. Please refresh to see it." },
    };

    [Theory]
    [MemberData(nameof(Conflicts))]
    public async Task TwoPeopleAtTheSameMoment_IsExplainedInsteadOfAnUnexpectedError(Exception exception, string expected)
    {
        var (status, body) = await HandleAsync(exception);

        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Equal(expected, body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task AnyOtherDatabaseError_StaysAnUnexpectedOne()
    {
        var (status, body) = await HandleAsync(RefusedByTheDatabase(PostgresErrorCodes.ForeignKeyViolation));

        Assert.Equal(StatusCodes.Status500InternalServerError, status);
        Assert.Equal("An unexpected error occurred.", body.GetProperty("title").GetString());
    }

    private static async Task<(int Status, JsonElement Body)> HandleAsync(Exception exception)
    {
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };

        Assert.True(await new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance).TryHandleAsync(context, exception, default));

        context.Response.Body.Position = 0;
        return (context.Response.StatusCode, (await JsonDocument.ParseAsync(context.Response.Body)).RootElement);
    }
}
