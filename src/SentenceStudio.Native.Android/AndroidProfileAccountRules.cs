using SentenceStudio.Contracts.Auth;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

/// <summary>What Profile shows and does after Delete My Account answered.</summary>
/// <param name="FollowAuth">The session ended (deleted, or the owner changed): the shell follows the presenter's state to Sign In.</param>
/// <param name="DeletedNotice">Sign In says "Account deleted."</param>
/// <param name="ErrorKey">A refusal Profile shows, with the server's reason when it is a known one.</param>
internal sealed record AndroidAccountDeleteOutcome(
    bool FollowAuth, bool DeletedNotice, string? ErrorKey, string? ErrorDetailKey);

/// <summary>
/// Profile's Change Password and Delete My Account decisions (source Profile.razor; iOS
/// AppController.Profile), apart from the Compose shell so they run as code in tests.
/// </summary>
internal static class AndroidProfileAccountRules
{
    /// <summary>Source CanChangePassword: all three fields and a password the policy accepts.</summary>
    public static bool CanChangePassword(string current, string replacement, string confirm) =>
        !string.IsNullOrWhiteSpace(current)
        && PasswordPolicy.IsSatisfied(replacement)
        && !string.IsNullOrWhiteSpace(confirm);

    /// <summary>Source ChangePassword: the two new passwords match, then the policy; null sends it.</summary>
    public static string? PasswordError(string replacement, string confirm) =>
        replacement != confirm ? "Profile_PasswordsDoNotMatch"
        : !PasswordPolicy.IsSatisfied(replacement) ? "PasswordPolicy_Error_Generic"
        : null;

    /// <summary>
    /// A deletion signs out with the notice; a refusal keeps the session and names the reason,
    /// unless the owner changed meanwhile (the presenter already ended the session).
    /// </summary>
    public static AndroidAccountDeleteOutcome AfterDelete(NativeAccountDeletionResult result) =>
        result.Deleted ? new(FollowAuth: true, DeletedNotice: true, null, null)
        : result.AuthState.UserId is null ? new(FollowAuth: true, DeletedNotice: false, null, null)
        : new(FollowAuth: false, DeletedNotice: false, "Profile_DeletionFailed", result.FailureDetailKey);
}
