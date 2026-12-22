#nullable enable
using System.Threading.Tasks;

namespace SentenceStudio.Services;

public interface IAuthService
{
    Task<AuthResult?> SignInAsync();
    Task<AuthResult?> SignInAsync(string email, string password);
    Task<AuthResult?> RegisterAsync(string email, string password, string displayName);
    Task<AuthRegistrationResult> RegisterWithOutcomeAsync(
        string email, string password, string displayName,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new AuthRegistrationResult(AuthRegistrationOutcome.Unavailable));
    Task<AuthPasswordRecoveryResult> RequestPasswordRecoveryAsync(
        string email, CancellationToken cancellationToken = default) =>
        Task.FromResult(new AuthPasswordRecoveryResult(AuthPasswordRecoveryOutcome.Unavailable));
    Task SignOutAsync();
    Task<bool> DeleteAccountAsync();
    async Task<AuthAccountDeletionResult> DeleteAccountWithOutcomeAsync() =>
        new(await DeleteAccountAsync());
    Task<bool> ChangePasswordAsync(string currentPassword, string newPassword);
    Task<string?> GetAccessTokenAsync(string[] scopes);
    bool IsSignedIn { get; }

    /// <summary>
    /// The learner of a session kept offline: the start-up renewal got no answer from the server,
    /// so the saved, expired token's owner stays signed in on this device until a renewal
    /// succeeds or the server refuses it. Null when the session is not offline.
    /// </summary>
    string? OfflineSessionOwner => null;
    string? UserName { get; }

    /// <summary>
    /// Returns true if a refresh token exists in persistent storage,
    /// meaning the user has an active session even if the JWT is expired.
    /// </summary>
    Task<bool> HasStoredSessionAsync();
}
