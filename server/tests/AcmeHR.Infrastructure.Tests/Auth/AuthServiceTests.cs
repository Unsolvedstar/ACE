using AcmeHR.Application.Auth;
using AcmeHR.Application.Notifications;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Auth;
using AcmeHR.Infrastructure.Identity;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Auth;

public class AuthServiceTests
{
    private static JwtTokenGenerator CreateTokenGenerator() => new(Options.Create(new JwtSettings
    {
        Key = "test-signing-key-at-least-32-characters-long!",
        Issuer = "Test",
        Audience = "Test",
        ExpiryMinutes = 60,
    }));

    private static INotificationService CreateNotificationService() => Mock.Of<INotificationService>();

    private static async Task<(AuthService Service, string RefreshToken)> SignInAsync(ApplicationDbContext dbContext)
    {
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var user = new AppUser { Id = employee.UserId, Email = "miner@example.com", UserName = "miner@example.com" };

        var userManager = MockUserManagerFactory.Create();
        userManager.Setup(m => m.FindByEmailAsync(user.Email)).ReturnsAsync(user);
        userManager.Setup(m => m.FindByIdAsync(user.Id.ToString())).ReturnsAsync(user);
        userManager.Setup(m => m.CheckPasswordAsync(user, It.IsAny<string>())).ReturnsAsync(true);
        userManager.Setup(m => m.ResetAccessFailedCountAsync(user)).ReturnsAsync(IdentityResult.Success);

        var service = new AuthService(userManager.Object, dbContext, CreateTokenGenerator(), CreateNotificationService());
        var login = await service.LoginAsync(new LoginRequest(user.Email, "correct-password"));

        return (service, login.Value!.RefreshToken);
    }

    [Fact]
    public async Task Login_LockedOutAccount_FailsWithoutCheckingPassword()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var user = new AppUser { Id = employee.UserId, Email = "locked@example.com", UserName = "locked@example.com" };

        var userManager = MockUserManagerFactory.Create();
        userManager.Setup(m => m.FindByEmailAsync(user.Email)).ReturnsAsync(user);
        userManager.Setup(m => m.IsLockedOutAsync(user)).ReturnsAsync(true);

        var service = new AuthService(userManager.Object, dbContext, CreateTokenGenerator(), CreateNotificationService());

        var result = await service.LoginAsync(new LoginRequest(user.Email, "whatever"));

        Assert.False(result.Succeeded);
        Assert.Contains("locked", result.Errors.Single(), StringComparison.OrdinalIgnoreCase);
        userManager.Verify(m => m.CheckPasswordAsync(It.IsAny<AppUser>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Login_WrongPassword_RecordsFailedAttempt()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var user = new AppUser { Id = employee.UserId, Email = "wrongpw@example.com", UserName = "wrongpw@example.com" };

        var userManager = MockUserManagerFactory.Create();
        userManager.Setup(m => m.FindByEmailAsync(user.Email)).ReturnsAsync(user);
        userManager.Setup(m => m.IsLockedOutAsync(user)).ReturnsAsync(false);
        userManager.Setup(m => m.CheckPasswordAsync(user, It.IsAny<string>())).ReturnsAsync(false);
        userManager.Setup(m => m.AccessFailedAsync(user)).ReturnsAsync(IdentityResult.Success);

        var service = new AuthService(userManager.Object, dbContext, CreateTokenGenerator(), CreateNotificationService());

        var result = await service.LoginAsync(new LoginRequest(user.Email, "wrong-password"));

        Assert.False(result.Succeeded);
        userManager.Verify(m => m.AccessFailedAsync(user), Times.Once);
    }

    [Fact]
    public async Task Login_CorrectPassword_ResetsFailedAttemptCounter()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var user = new AppUser { Id = employee.UserId, Email = "correct@example.com", UserName = "correct@example.com" };

        var userManager = MockUserManagerFactory.Create();
        userManager.Setup(m => m.FindByEmailAsync(user.Email)).ReturnsAsync(user);
        userManager.Setup(m => m.IsLockedOutAsync(user)).ReturnsAsync(false);
        userManager.Setup(m => m.CheckPasswordAsync(user, It.IsAny<string>())).ReturnsAsync(true);
        userManager.Setup(m => m.ResetAccessFailedCountAsync(user)).ReturnsAsync(IdentityResult.Success);

        var service = new AuthService(userManager.Object, dbContext, CreateTokenGenerator(), CreateNotificationService());

        var result = await service.LoginAsync(new LoginRequest(user.Email, "correct-password"));

        Assert.True(result.Succeeded);
        userManager.Verify(m => m.ResetAccessFailedCountAsync(user), Times.Once);
    }

    [Fact]
    public async Task Login_DeactivatedEmployee_IsRefusedAndGetsNoSession()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        employee.IsActive = false;
        dbContext.SaveChanges();
        var user = new AppUser { Id = employee.UserId, Email = "left@example.com", UserName = "left@example.com" };

        var userManager = MockUserManagerFactory.Create();
        userManager.Setup(m => m.FindByEmailAsync(user.Email)).ReturnsAsync(user);
        userManager.Setup(m => m.CheckPasswordAsync(user, "correct-password")).ReturnsAsync(true);
        userManager.Setup(m => m.ResetAccessFailedCountAsync(user)).ReturnsAsync(IdentityResult.Success);
        userManager.Setup(m => m.AccessFailedAsync(user)).ReturnsAsync(IdentityResult.Success);

        var service = new AuthService(userManager.Object, dbContext, CreateTokenGenerator(), CreateNotificationService());

        var result = await service.LoginAsync(new LoginRequest(user.Email, "correct-password"));

        Assert.False(result.Succeeded);
        Assert.Contains("deactivated", result.Errors.Single());
        Assert.Empty(dbContext.RefreshTokens);

        // Someone guessing passwords must not learn that this is a real, deactivated account.
        var wrongPassword = await service.LoginAsync(new LoginRequest(user.Email, "a-guess"));
        Assert.Equal("Invalid email or password.", wrongPassword.Errors.Single());
    }

    [Fact]
    public async Task Refresh_AfterTheEmployeeIsDeactivated_IsRefused()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var user = new AppUser { Id = employee.UserId, Email = "refresh@example.com", UserName = "refresh@example.com" };

        var userManager = MockUserManagerFactory.Create();
        userManager.Setup(m => m.FindByEmailAsync(user.Email)).ReturnsAsync(user);
        userManager.Setup(m => m.FindByIdAsync(user.Id.ToString())).ReturnsAsync(user);
        userManager.Setup(m => m.CheckPasswordAsync(user, It.IsAny<string>())).ReturnsAsync(true);
        userManager.Setup(m => m.ResetAccessFailedCountAsync(user)).ReturnsAsync(IdentityResult.Success);

        var service = new AuthService(userManager.Object, dbContext, CreateTokenGenerator(), CreateNotificationService());
        var login = await service.LoginAsync(new LoginRequest(user.Email, "correct-password"));
        var refreshed = await service.RefreshAsync(new RefreshTokenRequest(login.Value!.RefreshToken));
        Assert.True(refreshed.Succeeded);

        employee.IsActive = false;
        dbContext.SaveChanges();
        var result = await service.RefreshAsync(new RefreshTokenRequest(refreshed.Value!.RefreshToken));

        Assert.False(result.Succeeded);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task Refresh_WhenTheReplyGotLost_WorksAgainWithTheSameToken()
    {
        using var dbContext = TestDbContextFactory.Create();
        var (service, token) = await SignInAsync(dbContext);

        var lost = await service.RefreshAsync(new RefreshTokenRequest(token));
        var again = await service.RefreshAsync(new RefreshTokenRequest(token));

        Assert.True(again.Succeeded);

        // Two browser tabs can renew at the same moment, and then both replies do arrive. Whichever
        // token the browser ends up keeping has to work.
        Assert.True((await service.RefreshAsync(new RefreshTokenRequest(lost.Value!.RefreshToken))).Succeeded);
        Assert.True((await service.RefreshAsync(new RefreshTokenRequest(again.Value!.RefreshToken))).Succeeded);
    }

    [Fact]
    public async Task Refresh_OnceTheNewTokenHasBeenUsed_RefusesTheOldOne()
    {
        using var dbContext = TestDbContextFactory.Create();
        var (service, token) = await SignInAsync(dbContext);

        var renewed = await service.RefreshAsync(new RefreshTokenRequest(token));
        Assert.True((await service.RefreshAsync(new RefreshTokenRequest(renewed.Value!.RefreshToken))).Succeeded);

        Assert.False((await service.RefreshAsync(new RefreshTokenRequest(token))).Succeeded);
    }

    [Fact]
    public async Task Refresh_AFewMinutesAfterItsFirstUse_RefusesTheOldToken()
    {
        using var dbContext = TestDbContextFactory.Create();
        var (service, token) = await SignInAsync(dbContext);
        await service.RefreshAsync(new RefreshTokenRequest(token));

        var oldToken = dbContext.RefreshTokens.Single(t => t.RevokedAtUtc != null);
        oldToken.RevokedAtUtc = oldToken.RevokedAtUtc!.Value.AddMinutes(-4);
        dbContext.SaveChanges();
        Assert.True((await service.RefreshAsync(new RefreshTokenRequest(token))).Succeeded);

        // Six minutes after its first use. Using it in between must not have bought it more time.
        oldToken.RevokedAtUtc = oldToken.RevokedAtUtc!.Value.AddMinutes(-2);
        dbContext.SaveChanges();
        Assert.False((await service.RefreshAsync(new RefreshTokenRequest(token))).Succeeded);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_AnExpiredToken_IsRefused(bool wasJustUsed)
    {
        using var dbContext = TestDbContextFactory.Create();
        var (service, token) = await SignInAsync(dbContext);
        var stored = dbContext.RefreshTokens.Single();
        if (wasJustUsed)
        {
            await service.RefreshAsync(new RefreshTokenRequest(token));
        }

        stored.ExpiresAtUtc = DateTime.UtcNow.AddSeconds(-1);
        dbContext.SaveChanges();

        Assert.False((await service.RefreshAsync(new RefreshTokenRequest(token))).Succeeded);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Logout_EndsBothTheNewTokenAndTheOneItReplaced(bool newTokenArrived)
    {
        using var dbContext = TestDbContextFactory.Create();
        var (service, oldToken) = await SignInAsync(dbContext);
        var newToken = (await service.RefreshAsync(new RefreshTokenRequest(oldToken))).Value!.RefreshToken;

        // Without the new token, the old one is all the app has to sign out with.
        await service.LogoutAsync(new LogoutRequest(newTokenArrived ? newToken : oldToken));

        Assert.False((await service.RefreshAsync(new RefreshTokenRequest(oldToken))).Succeeded);
        Assert.False((await service.RefreshAsync(new RefreshTokenRequest(newToken))).Succeeded);
    }

    [Fact]
    public async Task Login_UnknownEmail_FailsWithoutLockoutCheck()
    {
        using var dbContext = TestDbContextFactory.Create();
        var userManager = MockUserManagerFactory.Create();
        userManager.Setup(m => m.FindByEmailAsync("nobody@example.com")).ReturnsAsync((AppUser?)null);

        var service = new AuthService(userManager.Object, dbContext, CreateTokenGenerator(), CreateNotificationService());

        var result = await service.LoginAsync(new LoginRequest("nobody@example.com", "whatever"));

        Assert.False(result.Succeeded);
        userManager.Verify(m => m.IsLockedOutAsync(It.IsAny<AppUser>()), Times.Never);
    }
}
