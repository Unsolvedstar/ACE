using AcmeHR.Domain.Entities;

namespace AcmeHR.Application.Common.Interfaces;

public interface IJwtTokenGenerator
{
    /// <param name="securityStamp">Changes with the account's password, and ends every token from before.</param>
    (string Token, DateTime ExpiresAtUtc) GenerateToken(Guid userId, string email, string? securityStamp, Employee employee);
}
