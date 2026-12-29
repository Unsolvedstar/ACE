using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Auth;

internal static class OpenSessions
{
    /// <summary>
    /// Signs someone out everywhere, or everywhere but in the session with the given refresh token.
    /// </summary>
    public static async Task EndSessionsAsync(
        this ApplicationDbContext dbContext, Guid userId, string? exceptRefreshToken, CancellationToken cancellationToken)
    {
        var tokens = await dbContext.RefreshTokens
            .Where(t => t.UserId == userId)
            .ToListAsync(cancellationToken);

        // That token may have just been renewed. The session goes on under the one that replaced it.
        var kept = exceptRefreshToken is null
            ? null
            : tokens.Find(t => t.TokenHash == AuthService.HashToken(exceptRefreshToken));

        foreach (var token in tokens.Where(t => t.RevokedAtUtc is null && t.Id != kept?.Id && t.Id != kept?.ReplacedByTokenId))
        {
            token.RevokedAtUtc = DateTime.UtcNow;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
