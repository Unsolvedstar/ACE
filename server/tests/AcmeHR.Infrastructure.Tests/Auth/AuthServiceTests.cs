using AcmeHR.Application.Auth;
using AcmeHR.Application.Notifications;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Auth;
using AcmeHR.Infrastructure.Identity;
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
