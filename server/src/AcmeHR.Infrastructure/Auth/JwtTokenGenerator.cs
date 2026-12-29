using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AcmeHR.Application.Common.Interfaces;
using AcmeHR.Domain.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace AcmeHR.Infrastructure.Auth;

public class JwtTokenGenerator(IOptions<JwtSettings> options) : IJwtTokenGenerator
{
    internal const string StampClaim = "stamp";

    private readonly JwtSettings _settings = options.Value;

    // Anyone can read what's in a token, so the stamp itself, which is a secret, doesn't go into it.
    internal static string HashStamp(string? securityStamp) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(securityStamp ?? string.Empty)));

    public (string Token, DateTime ExpiresAtUtc) GenerateToken(
        Guid userId, string email, string? securityStamp, Employee employee)
    {
        var expiresAtUtc = DateTime.UtcNow.AddMinutes(_settings.ExpiryMinutes);

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, email),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim("employeeId", employee.Id.ToString()),
            new Claim("employeeNumber", employee.EmployeeNumber),
            new Claim("fullName", employee.FullName),
            new Claim(ClaimTypes.Role, employee.Role.ToString()),
            new Claim(StampClaim, HashStamp(securityStamp))
        };

        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_settings.Key));
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _settings.Issuer,
            audience: _settings.Audience,
            claims: claims,
            expires: expiresAtUtc,
            signingCredentials: credentials);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAtUtc);
    }
}
