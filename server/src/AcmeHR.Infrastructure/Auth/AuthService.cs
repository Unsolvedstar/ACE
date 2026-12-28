using System.Security.Cryptography;
using AcmeHR.Application.Auth;
using AcmeHR.Application.Common;
using AcmeHR.Application.Common.Interfaces;
using AcmeHR.Application.Notifications;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Identity;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Auth;

public class AuthService(
    UserManager<AppUser> userManager,
    ApplicationDbContext dbContext,
    IJwtTokenGenerator jwtTokenGenerator,
    INotificationService notificationService) : IAuthService
{
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(14);

    private const string DeactivatedMessage = "This account has been deactivated. Please contact HR.";

    public async Task<AuthResult<AuthResponse>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Role != EmployeeRole.Employee)
        {
            return AuthResult<AuthResponse>.Failure(
                "Self-registration is only available for the Employee role. Ask HR to assign a different role after you sign up.");
        }

        var siteExists = await dbContext.Sites.AnyAsync(s => s.Id == request.SiteId, cancellationToken);
        if (!siteExists)
        {
            return AuthResult<AuthResponse>.Failure("The specified site does not exist.");
        }

        Guid? managerId = null;
        if (!string.IsNullOrWhiteSpace(request.ManagerEmployeeNumber))
        {
            var manager = await dbContext.Employees
                .FirstOrDefaultAsync(e => e.EmployeeNumber == request.ManagerEmployeeNumber, cancellationToken);
            if (manager is null)
            {
                return AuthResult<AuthResponse>.Failure(
                    $"No employee found with manager number '{request.ManagerEmployeeNumber}'.");
            }

            managerId = manager.Id;
        }

        var user = new AppUser
        {
            UserName = request.Email,
            Email = request.Email
        };

        var createResult = await userManager.CreateAsync(user, request.Password);
        if (!createResult.Succeeded)
        {
            return AuthResult<AuthResponse>.Failure(createResult.Errors.Select(e => e.Description).ToArray());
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
            EmployeeNumber = request.EmployeeNumber,
            FirstName = request.FirstName,
            LastName = request.LastName,
            JobTitle = request.JobTitle,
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
                $"{employee.FullName} requested the {requestedRole} role at registration.",
                "/settings",
                cancellationToken);
        }

        var (token, expiresAtUtc) = jwtTokenGenerator.GenerateToken(user.Id, user.Email!, employee);
        var refreshToken = await IssueRefreshTokenAsync(user.Id, cancellationToken);

        return AuthResult<AuthResponse>.Success(
            new AuthResponse(token, expiresAtUtc, employee.Id, employee.FullName, employee.Role, refreshToken));
    }

    public async Task<AuthResult<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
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
            return AuthResult<AuthResponse>.Failure("No employee profile is linked to this account.");
        }

        // Only said once the password has checked out, so it can't be used to find out who works here.
        if (!employee.IsActive)
        {
            return AuthResult<AuthResponse>.Failure(DeactivatedMessage);
        }

        var (token, expiresAtUtc) = jwtTokenGenerator.GenerateToken(user.Id, user.Email!, employee);
        var refreshToken = await IssueRefreshTokenAsync(user.Id, cancellationToken);

        return AuthResult<AuthResponse>.Success(
            new AuthResponse(token, expiresAtUtc, employee.Id, employee.FullName, employee.Role, refreshToken));
    }

    public async Task<string?> RequestPasswordResetAsync(string email, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            return null;
        }

        return await userManager.GeneratePasswordResetTokenAsync(user);
    }

    public async Task<AuthResult<bool>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return AuthResult<bool>.Failure("Invalid email or reset token.");
        }

        var result = await userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);

        return result.Succeeded
            ? AuthResult<bool>.Success(true)
            : AuthResult<bool>.Failure(result.Errors.Select(e => e.Description).ToArray());
    }

    public async Task<AuthResult<AuthResponse>> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        var tokenHash = HashToken(request.RefreshToken);
        var existing = await dbContext.RefreshTokens
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

        if (existing is null || !existing.IsActive)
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

        // Rotate: revoke the presented token and issue a fresh one, so a stolen refresh token
        // can only be replayed once before this legitimate client's next refresh invalidates it.
        existing.RevokedAtUtc = DateTime.UtcNow;

        var (newAccessToken, expiresAtUtc) = jwtTokenGenerator.GenerateToken(user.Id, user.Email!, employee);
        var newRefreshToken = await IssueRefreshTokenAsync(user.Id, cancellationToken);

        return AuthResult<AuthResponse>.Success(
            new AuthResponse(newAccessToken, expiresAtUtc, employee.Id, employee.FullName, employee.Role, newRefreshToken));
    }

    public async Task LogoutAsync(LogoutRequest request, CancellationToken cancellationToken = default)
    {
        var tokenHash = HashToken(request.RefreshToken);
        var existing = await dbContext.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);
        if (existing is not null && existing.RevokedAtUtc is null)
        {
            existing.RevokedAtUtc = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task<string> IssueRefreshTokenAsync(Guid userId, CancellationToken cancellationToken)
    {
        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        dbContext.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = HashToken(rawToken),
            ExpiresAtUtc = DateTime.UtcNow.Add(RefreshTokenLifetime),
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return rawToken;
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}
