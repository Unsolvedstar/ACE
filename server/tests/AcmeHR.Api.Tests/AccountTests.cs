using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AcmeHR.Application.Account;
using AcmeHR.Application.Auth;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Identity;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AcmeHR.Api.Tests;

/// <summary>Registering, signing in and passwords, all the way from the request to the database.</summary>
public class AccountTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private const string Password = "Correct-Horse-1!";
    private const string NewPassword = "Battery-Staple-2!";

    private readonly HttpClient _client = factory.CreateClient();
    private readonly Site _site = new() { Id = Guid.NewGuid(), Name = $"Mine {Guid.NewGuid()}", Location = "Limpopo" };

    public Task InitializeAsync() => WithDatabaseAsync(async (services, dbContext) =>
    {
        var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roles.RoleExistsAsync(nameof(EmployeeRole.Employee)))
        {
            await roles.CreateAsync(new IdentityRole<Guid>(nameof(EmployeeRole.Employee)));
        }

        dbContext.Sites.Add(_site);
        await dbContext.SaveChangesAsync();
    });

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task WithDatabaseAsync(Func<IServiceProvider, ApplicationDbContext, Task> action)
    {
        using var scope = factory.Services.CreateScope();
        await action(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private RegisterRequest Miner(string email, string employeeNumber) =>
        new(email, Password, "Sam", "Miner", employeeNumber, "Driller", EmployeeRole.Employee, _site.Id);

    private Task<HttpResponseMessage> RegisterAsync(RegisterRequest request) => _client.PostAsJsonAsync("/api/auth/register", request);

    private async Task<AuthResponse> SignInAsync(string email, string password)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    private Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        _client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(refreshToken));

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, AuthResponse session, object? body = null) =>
        _client.SendAsync(new HttpRequestMessage(method, path)
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken) },
            Content = body is null ? null : JsonContent.Create(body),
        });

    private async Task<HttpStatusCode> UseAsync(AuthResponse session) =>
        (await SendAsync(HttpMethod.Get, "/api/account/profile", session)).StatusCode;

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return [.. body.GetProperty("errors").EnumerateArray().Select(error => error.GetString()!)];
    }

    // This used to end in "something went wrong", with an account left behind that couldn't be used, and an email
    // address that couldn't be registered any more.
    [Fact]
    public async Task Register_WithATakenEmployeeNumber_SaysSoAndCanBeTriedAgain()
    {
        await RegisterAsync(Miner("first@example.com", "LM-7"));

        Assert.Equal(
            ["Employee number 'lm-7' is already registered. Please check it, or ask HR for help."],
            await ErrorsAsync(await RegisterAsync(Miner("second@example.com", "lm-7"))));

        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync(Miner("second@example.com", "LM-8"))).StatusCode);
    }

    [Fact]
    public async Task Register_AfterAnAttemptThatStoppedHalfway_StartsOver()
    {
        await WithDatabaseAsync(async (services, _) =>
        {
            var leftover = new AppUser { UserName = "halfway@example.com", Email = "halfway@example.com" };
            var created = await services.GetRequiredService<UserManager<AppUser>>().CreateAsync(leftover, NewPassword);
            Assert.True(created.Succeeded);
        });

        var login = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("halfway@example.com", NewPassword));
        Assert.Contains("Please register again.", await login.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync(Miner("halfway@example.com", "HALF-1"))).StatusCode);
        Assert.Equal("Sam Miner", (await SignInAsync("halfway@example.com", Password)).FullName);
    }

    [Theory]
    [InlineData("Zoë", "Müller-O’Neil", "zoe.o'neil@example.com", "Zoë Müller-O’Neil")]
    [InlineData(" Nomfundo ", " Dlamini", " nomfundo@example.com ", "Nomfundo Dlamini")]
    public async Task Register_TakesNamesAndAddressesTheWayPeopleTypeThem(
        string firstName, string lastName, string email, string expectedName)
    {
        var request = Miner(email, $"N-{Guid.NewGuid():N}"[..12]) with { FirstName = firstName, LastName = lastName };

        var response = await RegisterAsync(request);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Equal(expectedName, (await SignInAsync(email.Trim() + " ", Password)).FullName);
    }

    [Fact]
    public async Task Register_WithATakenEmailAddress_SaysSoOnceAndDoesNotMentionAUserName()
    {
        await RegisterAsync(Miner("taken@example.com", "TAKEN-1"));

        var errors = await ErrorsAsync(await RegisterAsync(Miner("taken@example.com", "TAKEN-2")));

        Assert.Equal(["Email 'taken@example.com' is already taken."], errors);
    }

    [Fact]
    public async Task Register_AtAClosedSiteOrUnderSomeoneWhoLeft_IsRefused()
    {
        var closed = new Site { Id = Guid.NewGuid(), Name = "Closed mine", Location = "Limpopo", IsActive = false };
        await RegisterAsync(Miner("gone@example.com", "GONE-1"));
        await WithDatabaseAsync(async (_, dbContext) =>
        {
            dbContext.Sites.Add(closed);
            (await dbContext.Employees.SingleAsync(e => e.EmployeeNumber == "GONE-1")).IsActive = false;
            await dbContext.SaveChangesAsync();
        });

        var request = Miner("newcomer@example.com", "NEW-1");
        Assert.Equal(["The specified site does not exist."], await ErrorsAsync(await RegisterAsync(request with { SiteId = closed.Id })));
        Assert.Equal(
            ["No employee found with manager number 'GONE-1'."],
            await ErrorsAsync(await RegisterAsync(request with { ManagerEmployeeNumber = "GONE-1" })));
    }

    // Someone who changes their password because another person knows it has to be rid of that person.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // The session was renewed just before, and the page still sent the token from before that.
    public async Task ChangePassword_EndsEveryOtherSessionAtOnce(bool renewedJustBefore)
    {
        var email = $"change-{renewedJustBefore}@example.com";
        await RegisterAsync(Miner(email, $"CHANGE-{renewedJustBefore}"));
        var stolen = await SignInAsync(email, Password);
        var mine = await SignInAsync(email, Password);
        var renewed = renewedJustBefore
            ? (await (await RefreshAsync(mine.RefreshToken)).Content.ReadFromJsonAsync<AuthResponse>())!
            : mine;

        var changed = await SendAsync(
            HttpMethod.Post, "/api/account/change-password", renewed, new ChangePasswordRequest(Password, NewPassword, mine.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await UseAsync(stolen));
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(stolen.RefreshToken)).StatusCode);

        // Their own goes on: the apps answer the first refusal by renewing it.
        Assert.Equal(HttpStatusCode.Unauthorized, await UseAsync(renewed));
        var goesOn = await RefreshAsync(renewed.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, goesOn.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await UseAsync((await goesOn.Content.ReadFromJsonAsync<AuthResponse>())!));
    }

    [Fact]
    public async Task ChangePassword_WithAWrongCurrentPassword_ChangesNothing()
    {
        await RegisterAsync(Miner("wrong@example.com", "WRONG-1"));
        var phone = await SignInAsync("wrong@example.com", Password);
        var laptop = await SignInAsync("wrong@example.com", Password);

        var changed = await SendAsync(
            HttpMethod.Post, "/api/account/change-password", laptop,
            new ChangePasswordRequest("Not-My-Password-1!", NewPassword, laptop.RefreshToken));

        Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await UseAsync(phone));
        await SignInAsync("wrong@example.com", Password);
    }

    [Fact]
    public async Task ResetPassword_EndsAllSessionsUnlocksTheAccountAndWorksOnlyOnce()
    {
        const string email = "forgot@example.com";
        await RegisterAsync(Miner(email, "FORGOT-1"));
        var session = await SignInAsync(email, Password);
        for (var i = 0; i < 5; i++)
        {
            await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "A-Guess-1!"));
        }

        var token = string.Empty;
        await WithDatabaseAsync(async (services, _) =>
        {
            var users = services.GetRequiredService<UserManager<AppUser>>();
            var user = (await users.FindByEmailAsync(email))!;
            Assert.True(await users.IsLockedOutAsync(user));
            token = await users.GeneratePasswordResetTokenAsync(user);
        });

        var reset = new ResetPasswordRequest(email + " ", token, NewPassword);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsJsonAsync("/api/auth/reset-password", reset)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await UseAsync(session));
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(session.RefreshToken)).StatusCode);
        await SignInAsync(email, NewPassword);

        Assert.Equal(
            ["This link has expired or has already been used. Please ask for a new one."],
            await ErrorsAsync(await _client.PostAsJsonAsync("/api/auth/reset-password", reset)));
    }

    // Otherwise someone could go on for up to an hour with rights that they no longer have.
    [Fact]
    public async Task NewRole_CountsFromTheNextRequestOn()
    {
        await RegisterAsync(Miner("promoted@example.com", "PROMOTED-1"));
        var session = await SignInAsync("promoted@example.com", Password);
        Assert.Equal(HttpStatusCode.OK, await UseAsync(session));

        await WithDatabaseAsync(async (_, dbContext) =>
        {
            (await dbContext.Employees.SingleAsync(e => e.Id == session.EmployeeId)).Role = EmployeeRole.LineManager;
            await dbContext.SaveChangesAsync();
        });

        Assert.Equal(HttpStatusCode.Unauthorized, await UseAsync(session));
        var renewed = (await (await RefreshAsync(session.RefreshToken)).Content.ReadFromJsonAsync<AuthResponse>())!;
        Assert.Equal(EmployeeRole.LineManager, renewed.Role);
        Assert.Equal(HttpStatusCode.OK, await UseAsync(renewed));
    }

    private sealed class FakeMailer : IPasswordResetMailer
    {
        public bool CanSend => true;
        public List<string> SentTo { get; } = [];
        public void SendLinkInBackground(string email, string token) => SentTo.Add(email);
    }

    [Fact]
    public async Task ForgotPassword_SendsALinkWithoutSayingWhetherThereIsAnAccount()
    {
        await RegisterAsync(Miner("Mixed.Case@example.com", "MAIL-1"));
        var mailer = new FakeMailer();
        using var withMail = factory.WithWebHostBuilder(
            builder => builder.ConfigureTestServices(services => services.AddSingleton<IPasswordResetMailer>(mailer)));
        var client = withMail.CreateClient();
        async Task<string> AskAsync(string email)
        {
            var response = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(email));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }

        var known = await AskAsync("mixed.case@example.com ");
        var unknown = await AskAsync("nobody@example.com");

        Assert.Equal(known, unknown);
        Assert.Contains("on its way", known);
        // To the address on record, and not to one that only looks the same to the database.
        Assert.Equal(["Mixed.Case@example.com"], mailer.SentTo);
    }

    [Fact]
    public async Task ForgotPassword_WithoutAMailServer_DoesNotPromiseAnEmail()
    {
        await RegisterAsync(Miner("nomail@example.com", "NOMAIL-1"));

        var response = await _client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest("nomail@example.com"));

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Please ask your administrator for help.", body);
        Assert.DoesNotContain("token", body, StringComparison.OrdinalIgnoreCase);
    }

    // Anyone can open the registration page, so it shouldn't show how many people work where.
    [Fact]
    public async Task Sites_ForTheRegistrationPage_OnlySayWhatItNeeds()
    {
        var sites = await _client.GetFromJsonAsync<JsonElement>("/api/sites");

        var site = sites.EnumerateArray().Single(s => s.GetProperty("id").GetGuid() == _site.Id);
        Assert.Equal(["id", "name", "location"], site.EnumerateObject().Select(property => property.Name));
    }
}
