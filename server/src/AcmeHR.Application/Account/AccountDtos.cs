using AcmeHR.Domain.Enums;

namespace AcmeHR.Application.Account;

public record ProfileDto(
    Guid EmployeeId,
    string FullName,
    string Email,
    string EmployeeNumber,
    string JobTitle,
    EmployeeRole Role,
    string SiteName);

/// <param name="RefreshToken">
/// Of the session that the password is changed in. That one goes on, while all others end.
/// </param>
public record ChangePasswordRequest(string CurrentPassword, string NewPassword, string? RefreshToken = null);

public record SetSignatureRequest(string SignaturePngBase64);

public record SignatureDto(bool HasSignature, string? SignaturePngBase64, DateTime? UpdatedAtUtc);
