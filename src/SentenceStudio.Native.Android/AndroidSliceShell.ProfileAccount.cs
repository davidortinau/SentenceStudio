using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Profile's Change Password and Delete My Account (source Profile.razor; iOS
/// AppController.Profile) through the shared auth presenter, which sends each request only for
/// the trusted signed-in owner. Typed passwords never outlive the page.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private string _profileCurrentPassword = string.Empty;
    private string _profileNewPassword = string.Empty;
    private string _profileConfirmPassword = string.Empty;
    private string? _profilePasswordErrorKey;
    private bool _profilePasswordChanged;
    private bool _changingPassword;
    private bool _deletingAccount;
    private string? _profileDeleteErrorKey;
    private string? _profileDeleteErrorDetailKey;
    /// <summary>Sign In says "Account deleted." after a deletion, until the next sign-in step.</summary>
    private bool _accountDeletedNotice;

    /// <summary>Source CanChangePassword: all three fields and a password the policy accepts.</summary>
    private bool CanChangeProfilePassword =>
        !string.IsNullOrWhiteSpace(_profileCurrentPassword)
        && SentenceStudio.Contracts.Auth.PasswordPolicy.IsSatisfied(_profileNewPassword)
        && !string.IsNullOrWhiteSpace(_profileConfirmPassword);

    private void EditProfilePassword(Action set)
    {
        if (_changingPassword)
            return;
        set();
        _profilePasswordErrorKey = null;
        _profilePasswordChanged = false;
        // At once, so the field keeps its selection and IME composition.
        RenderMoreNow();
    }

    /// <summary>Source Profile.razor ChangePassword: match, then policy, then the server.</summary>
    private void ChangeProfilePassword() => Publish(() =>
    {
        if (_auth is null || _changingPassword || Busy.Value || _profile is not { IsOpen: true })
            return;
        if (_profileNewPassword != _profileConfirmPassword)
        {
            _profilePasswordErrorKey = "Profile_PasswordsDoNotMatch";
            return;
        }
        if (!SentenceStudio.Contracts.Auth.PasswordPolicy.IsSatisfied(_profileNewPassword))
        {
            _profilePasswordErrorKey = "PasswordPolicy_Error_Generic";
            return;
        }
        var auth = _auth;
        var current = _profileCurrentPassword;
        var replacement = _profileNewPassword;
        _changingPassword = true;
        _profilePasswordErrorKey = null;
        _profilePasswordChanged = false;
        Execute(async cancellationToken =>
        {
            var changed = false;
            try
            {
                changed = await auth.ChangePasswordAsync(current, replacement, cancellationToken);
            }
            finally
            {
                Publish(() =>
                {
                    _changingPassword = false;
                    if (changed)
                    {
                        _profileCurrentPassword = _profileNewPassword =
                            _profileConfirmPassword = string.Empty;
                        _profilePasswordChanged = true;
                    }
                    else
                        _profilePasswordErrorKey = "Profile_PasswordChangeFailed";
                });
            }
        });
    });

    /// <summary>
    /// Source Profile.razor ConfirmDelete: the server deletes the account, then Sign In shows
    /// "Account deleted." A refused request keeps the session and shows the reason on Profile.
    /// </summary>
    private void ConfirmProfileDelete() => Publish(() =>
    {
        if (_auth is null || _deletingAccount || Busy.Value
            || _profile is not { IsOpen: true, State.ShowDeleteConfirmation: true })
            return;
        var auth = _auth;
        _deletingAccount = true;
        _profileDeleteErrorKey = null;
        _profileDeleteErrorDetailKey = null;
        Execute(async cancellationToken =>
        {
            NativeAccountDeletionResult result;
            try
            {
                result = await auth.DeleteAccountAsync(cancellationToken);
            }
            finally
            {
                Publish(() => _deletingAccount = false);
            }
            if (!result.Deleted)
            {
                Publish(() =>
                {
                    // The page may already be released (a changed owner).
                    _profile?.CancelDelete();
                    // A changed owner already blocked the session; Sign In shows that state.
                    if (result.AuthState.UserId is not null)
                    {
                        _profileDeleteErrorKey = "Profile_DeletionFailed";
                        _profileDeleteErrorDetailKey = result.FailureDetailKey;
                    }
                });
                if (result.AuthState.UserId is null)
                    await HandleAuthAsync(result.AuthState, cancellationToken);
                return;
            }
            Publish(() =>
            {
                ClearProfileAccountFields();
                ShowPassword.Value = false;
                Password.Value = string.Empty;
                _accountDeletedNotice = true;
            });
            // The owner change closes every page and releases the owner's screens, as Sign Out does.
            await HandleAuthAsync(result.AuthState, cancellationToken);
        });
    });

    /// <summary>Leaving Profile, an owner change or a deletion: nothing typed or shown stays.</summary>
    private void ClearProfileAccountFields()
    {
        _profileCurrentPassword = _profileNewPassword = _profileConfirmPassword = string.Empty;
        _profilePasswordErrorKey = null;
        _profilePasswordChanged = false;
        _profileDeleteErrorKey = null;
        _profileDeleteErrorDetailKey = null;
    }
}
