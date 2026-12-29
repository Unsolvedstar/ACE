using Microsoft.AspNetCore.Identity;

namespace AcmeHR.Infrastructure.Identity;

/// <summary>
/// An account's user name is its email address, so people shouldn't read about a user name that they
/// never chose.
/// </summary>
public class AccountErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError InvalidUserName(string? userName) => InvalidEmail(userName);

    public override IdentityError DuplicateUserName(string userName) => DuplicateEmail(userName);

    public override IdentityError InvalidToken() => new()
    {
        Code = nameof(InvalidToken),
        Description = "This link has expired or has already been used. Please ask for a new one.",
    };
}
