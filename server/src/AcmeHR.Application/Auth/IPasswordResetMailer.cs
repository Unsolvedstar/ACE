namespace AcmeHR.Application.Auth;

public interface IPasswordResetMailer
{
    /// <summary>False until a mail server has been set up, see "Email" in the settings.</summary>
    bool CanSend { get; }

    /// <summary>
    /// Emails someone the link to choose a new password. Doesn't wait for it: how long the answer takes
    /// would tell whoever asks whether there is an account with this address.
    /// </summary>
    void SendLinkInBackground(string email, string token);
}
