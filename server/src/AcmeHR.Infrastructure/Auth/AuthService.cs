using System.Security.Cryptography;
using AcmeHR.Application.Auth;
using AcmeHR.Application.Common;
using AcmeHR.Application.Common.Interfaces;
using AcmeHR.Application.Notifications;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Common;
using AcmeHR.Infrastructure.Identity;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Auth;

public class AuthService(
    UserManager<AppUser> userManager,
    ApplicationDbContext dbContext,
    IJwtTokenGenerator jwtTokenGenerator,
    INotificationService notificationService,
    IPasswordResetMailer passwordResetMailer) : IAuthService
{
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(14);

    // How long a refresh token that has been used can be used again, see CanBeUsedAgainAsync.
    private static readonly TimeSpan LostReplyPeriod = TimeSpan.FromMinutes(5);

    private const string DeactivatedMessage = "This account has been deactivated. Please contact HR.";

    public async Task<AuthResult<AuthResponse>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Role != EmployeeRole.Employee)
        {
            return AuthResult<AuthResponse>.Failure(
                "Self-registration is only available for the Employee role. Ask HR to assign a different role after you sign up.");
        }

        var siteExists = await dbContext.Sites.AnyAsync(s => s.Id == request.SiteId && s.IsActive, cancellationToken);
        if (!siteExists)
        {
            return AuthResult<AuthResponse>.Failure("The specified site does not exist.");
        }

        Guid? managerId = null;
        if (!string.IsNullOrWhiteSpace(request.ManagerEmployeeNumber))
        {
            var manager = await dbContext.Employees
                .Where(e => e.IsActive)
                .FindByNumberAsync(request.ManagerEmployeeNumber, cancellationToken);
            if (manager is null)
            {
                return AuthResult<AuthResponse>.Failure(
                    $"No employee found with manager number '{request.ManagerEmployeeNumber}'.");
            }

            managerId = manager.Id;
        }

        var employeeNumber = request.EmployeeNumber.Trim();
        if (await dbContext.Employees.FindByNumberAsync(employeeNumber, cancellationToken) is not null)
        {
            return AuthResult<AuthResponse>.Failure(
                $"Employee number '{employeeNumber}' is already registered. Please check it, or ask HR for help.");
        }

        // Phones like to add a space after an address that they fill in.
        var email = request.Email.Trim();

        // All or nothing: an account without an employee can't be used, and would keep its email address
        // from being registered again.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var result = await CreateAccountAsync(request, email, employeeNumber, managerId, cancellationToken);
            if (result.Succeeded)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return result;
        }
        catch (DbUpdateException ex) when (ex.IsDuplicate())
        {
            // Two registrations arrived at the same moment, such as after a double click.
            return AuthResult<AuthResponse>.Failure(
                "This email address or employee number has just been registered. Try to sign in instead.");
        }
    }

    private async Task<AuthResult<AuthResponse>> CreateAccountAsync(
        RegisterRequest request, string email, string employeeNumber, Guid? managerId, CancellationToken cancellationToken)
    {
        // Registering used to be able to stop halfway. Whoever that happened to can try again.
        if (await userManager.FindByEmailAsync(email) is { } unfinished
            && !await dbContext.Employees.AnyAsync(e => e.UserId == unfinished.Id, cancellationToken))
        {
            await userManager.DeleteAsync(unfinished);
        }

        var user = new AppUser { UserName = email, Email = email };

        var createResult = await userManager.CreateAsync(user, request.Password);
        if (!createResult.Succeeded)
        {
            return AuthResult<AuthResponse>.Failure(createResult.Errors.Select(e => e.Description).Distinct().ToArray());
        }

        await userManager.AddToRoleAsync(user, request.Role.ToString());

        // Self-registration always grants the Employee role (enforced above); RequestedRole only
        // records what the registrant asked for so HR can review and grant it via SetRoleAsync.
        var requestedRole = request.RequestedRole.HasValue && request.RequestedRole.Value != EmployeeRole.Employee
            ? request.RequestedRole
            : null;

        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            EmployeeNumber = employeeNumber,
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            JobTitle = request.JobTitle.Trim(),
            Role = request.Role,
            RequestedRole = requestedRole,
            SiteId = request.SiteId,
            ManagerId = managerId
        };

        user.EmployeeId = employee.Id;

        dbContext.Employees.Add(employee);
        await dbContext.SaveChangesAsync(cancellationToken);
        await userManager.UpdateAsync(user);

        if (requestedRole.HasValue)
        {
            var hrEmployeeIds = await dbContext.Employees
                .Where(e => e.IsActive && e.Role == EmployeeRole.HR)
                .Select(e => e.Id)
                .ToListAsync(cancellationToken);

            await notificationService.CreateForManyAsync(
                hrEmployeeIds,
                $"{employee.FullName} requested the {requestedRole.Value.ToWords()} role at registration.",
                "/settings",
                cancellationToken);
        }

        var (token, expiresAtUtc) = jwtTokenGenerator.GenerateToken(user.Id, user.Email!, user.SecurityStamp, employee);
        var refreshToken = await IssueRefreshTokenAsync(user.Id, replaces: null, cancellationToken);

        return AuthResult<AuthResponse>.Success(
            new AuthResponse(token, expiresAtUtc, employee.Id, employee.FullName, employee.Role, refreshToken));
    }

    public async Task<AuthResult<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            return AuthResult<AuthResponse>.Failure("Invalid email or password.");
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            return AuthResult<AuthResponse>.Failure(
                "This account is temporarily locked after repeated failed sign-in attempts. Try again later.");
        }

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            await userManager.AccessFailedAsync(user);
            return AuthResult<AuthResponse>.Failure("Invalid email or password.");
        }

        await userManager.ResetAccessFailedCountAsync(user);

        var employee = await dbContext.Employees.FirstOrDefaultAsync(e => e.UserId == user.Id, cancellationToken);
        if (employee is null)
        {
            return AuthResult<AuthResponse>.Failure("The registration of this account wasn't completed. Please register again.");
        }

        // Only said once the password has checked out, so it can't be used to find out who works here.
        if (!employee.IsActive)
        {
            return AuthResult<AuthResponse>.Failure(DeactivatedMessage);
        }

        var (token, expiresAtUtc) = jwtTokenGenerator.GenerateToken(user.Id, user.Email!, user.SecurityStamp, employee);
        var refreshToken = await IssueRefreshTokenAsync(user.Id, replaces: null, cancellationToken);

        return AuthResult<AuthResponse>.Success(
            new AuthResponse(token, expiresAtUtc, employee.Id, employee.FullName, employee.Role, refreshToken));
    }

    public async Task<string?> RequestPasswordResetAsync(string email, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByEmailAsync(email.Trim());
        if (user is null)
        {
            return null;
        }

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        if (passwordResetMailer.CanSend)
        {
            passwordResetMailer.SendLinkInBackground(user.Email!, token);
        }

        return token;
    }

    public async Task<AuthResult<bool>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            return AuthResult<bool>.Failure("Invalid email or reset token.");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var result = await userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded)
        {
            return AuthResult<bool>.Failure(result.Errors.Select(e => e.Description).ToArray());
        }

        // Someone else may have been using the account. And whoever forgot their password has probably
        // locked it by guessing, but shouldn't have to wait now that they have a new one.
        await dbContext.EndSessionsAsync(user.Id, exceptRefreshToken: null, cancellationToken);
        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);
        await transaction.CommitAsync(cancellationToken);

        return AuthResult<bool>.Success(true);
    }

    public async Task<AuthResult<AuthResponse>> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        var tokenHash = HashToken(request.RefreshToken);
        var existing = await dbContext.RefreshTokens
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

        if (existing is null || !(existing.IsActive || await CanBeUsedAgainAsync(existing, cancellationToken)))
        {
            return AuthResult<AuthResponse>.Failure("Invalid or expired refresh token.");
        }

        var user = await userManager.FindByIdAsync(existing.UserId.ToString());
        if (user is null)
        {
            return AuthResult<AuthResponse>.Failure("Invalid or expired refresh token.");
        }

        var employee = await dbContext.Employees.FirstOrDefaultAsync(e => e.UserId == user.Id, cancellationToken);
        if (employee is null)
        {
            return AuthResult<AuthResponse>.Failure("No employee profile is linked to this account.");
        }

        if (!employee.IsActive)
        {
            return AuthResult<AuthResponse>.Failure(DeactivatedMessage);
        }

        var (newAccessToken, expiresAtUtc) = jwtTokenGenerator.GenerateToken(user.Id, user.Email!, user.SecurityStamp, employee);
        var newRefreshToken = await IssueRefreshTokenAsync(user.Id, replaces: existing, cancellationToken);

        return AuthResult<AuthResponse>.Success(
            new AuthResponse(newAccessToken, expiresAtUtc, employee.Id, employee.FullName, employee.Role, newRefreshToken));
    }

    public async Task LogoutAsync(LogoutRequest request, CancellationToken cancellationToken = default)
    {
        var tokenHash = HashToken(request.RefreshToken);
        var existing = await dbContext.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);
        if (existing is null)
        {
            return;
        }

        // A client that never received its new token signs out with the old one. The session goes on
        // under the new one, so that has to end too.
        var stillOpen = await dbContext.RefreshTokens
            .Where(t => (t.Id == existing.Id || t.Id == existing.ReplacedByTokenId) && t.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);

        foreach (var token in stillOpen)
        {
            token.RevokedAtUtc = DateTime.UtcNow;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    // A refresh token is meant to be used once, so that a stolen one is soon worthless. But if the reply
    // to a renewal gets lost, the client still has only its old token, and would be signed out for no
    // fault of its own. So for a few minutes the old one keeps working, until the new one is used or
    // signed out.
    private async Task<bool> CanBeUsedAgainAsync(RefreshToken token, CancellationToken cancellationToken) =>
        token.ExpiresAtUtc > DateTime.UtcNow
        && token.RevokedAtUtc > DateTime.UtcNow - LostReplyPeriod
        && await dbContext.RefreshTokens.AnyAsync(
            t => t.Id == token.ReplacedByTokenId && t.RevokedAtUtc == null, cancellationToken);

    private async Task<string> IssueRefreshTokenAsync(
        Guid userId, RefreshToken? replaces, CancellationToken cancellationToken)
    {
        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var token = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = HashToken(rawToken),
            ExpiresAtUtc = DateTime.UtcNow.Add(RefreshTokenLifetime),
        };
        dbContext.RefreshTokens.Add(token);

        if (replaces is not null)
        {
            // The time of its first use stays, so that using it again doesn't buy it more time.
            replaces.RevokedAtUtc ??= DateTime.UtcNow;
            replaces.ReplacedByTokenId = token.Id;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return rawToken;
    }

    internal static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}
