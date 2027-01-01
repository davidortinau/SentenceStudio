using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Profile's Change Password and Delete My Account (plan step 6; iOS AppController.Profile):
/// the same shared auth presenter calls, checks and texts as iOS. The presenter's owner checks
/// are covered by the Native tests; the Compose shell cannot be loaded off a device, so its
/// source is pinned.
/// </summary>
public sealed class AndroidProfileAccountContractTests
{
    private static string Head(string file) => File.ReadAllText(Path.Combine(
        typeof(AndroidProfileAccountContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, file));

    private static string Between(string source, string from, string to)
    {
        var start = source.IndexOf(from, StringComparison.Ordinal);
        var end = start < 0 ? -1 : source.IndexOf(to, start + from.Length, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, $"'{from}' then '{to}' not found.");
        return source[start..end];
    }

    [Fact]
    public void ChangePassword_MatchThenPolicyThenTheSharedPresenter()
    {
        var account = Head("AndroidSliceShell.ProfileAccount.cs");
        var change = Between(account, "private void ChangeProfilePassword()",
            "private void ConfirmProfileDelete()");
        // The rules (tested below) decide before anything is sent.
        var check = change.IndexOf("AndroidProfileAccountRules.PasswordError(_profileNewPassword, _profileConfirmPassword)", StringComparison.Ordinal);
        var send = change.IndexOf("auth.ChangePasswordAsync(current, replacement,", StringComparison.Ordinal);
        Assert.True(check > 0 && send > check);
        Assert.Contains("\"Profile_PasswordChangeFailed\"", change);
        // Success clears all three fields.
        Assert.Contains("_profileCurrentPassword = _profileNewPassword =", change);
        Assert.Contains("_profilePasswordChanged = true;", change);
        Assert.Contains("AndroidProfileAccountRules.CanChangePassword(",
            Between(account, "private bool CanChangeProfilePassword", ";"));

        var page = Head("AndroidSliceShell.Profile.Compose.cs");
        var card = Between(page, "private ComposableNode ProfilePasswordCard(",
            "private ComposableNode ProfilePasswordField(");
        foreach (var tag in new[]
                 {
                     "native.profile.password.current", "native.profile.password.new",
                     "native.profile.password.confirm", "native.profile.password.change",
                     "native.profile.password.error", "native.profile.password.status",
                 })
            Assert.Contains($"\"{tag}\"", card);
        Assert.Contains("ChangeProfilePassword, CanChangeProfilePassword && !Busy.Value", card);
        Assert.Contains("PasswordRuleRow(rule, palette, \"native.profile.rule\")", card);
        Assert.Contains("new PasswordVisualTransformation(",
            Between(page, "private ComposableNode ProfilePasswordField(", "ProfilePasswordKeyboard()\n"));
        Assert.DoesNotContain("NativeProfile_AccountActionUnavailable", page);
    }

    [Fact]
    public void DeleteAccount_AsksFirstThenUsesTheSharedPresenterAndSignsOut()
    {
        var account = Head("AndroidSliceShell.ProfileAccount.cs");
        var delete = Between(account, "private void ConfirmProfileDelete()",
            "private void ClearProfileAccountFields()");
        // Only from the open confirmation, once.
        Assert.Contains("State.ShowDeleteConfirmation: true", delete);
        Assert.Contains("_deletingAccount", delete);
        Assert.Contains("await auth.DeleteAccountAsync(cancellationToken)", delete);
        // A refusal keeps the session and names the reason; a changed owner goes to Sign In.
        Assert.Contains("_profile?.CancelDelete();", delete);
        Assert.Contains("var outcome = AndroidProfileAccountRules.AfterDelete(result);", delete);
        Assert.Contains("_profileDeleteErrorKey = outcome.ErrorKey;", delete);
        Assert.Contains("_profileDeleteErrorDetailKey = outcome.ErrorDetailKey;", delete);
        Assert.Contains("if (outcome.FollowAuth)", delete);
        // Success: the presenter signed out and cleared the owner; the shell follows its state.
        Assert.Contains("await HandleAuthAsync(result.AuthState, cancellationToken);", delete);
        Assert.Contains("_accountDeletedNotice = true;", delete);
        Assert.Contains("ClearProfileAccountFields();", delete);
        // Nothing else is deleted or reset here: no database, file or preference clearing.
        foreach (var banned in new[]
                 {
                     "File.", "Directory.", "Preferences", "EnsureDeleted", "ExecuteDelete",
                     "RemoveRange", "SecureStorage",
                 })
            Assert.DoesNotContain(banned, delete);

        var page = Head("AndroidSliceShell.Profile.Compose.cs");
        var dialog = Between(page, "private ComposableNode ProfileDeleteDialog(", "\n    }\n");
        Assert.Contains("new TextButton(ConfirmProfileDelete, enabled: !_deletingAccount && !Busy.Value)", dialog);
        Assert.Contains("\"Profile_DeleteConfirmationMessage\"", dialog);
        Assert.Contains("\"Profile_ConfirmDelete\"", dialog);
        Assert.Contains("\"native.profile.delete.confirm\"", dialog);
        Assert.Contains("\"native.profile.delete.cancel\"", dialog);
        Assert.Contains("\"native.profile.delete.error\"", page);

        Assert.Contains("_accountDeletedNotice", Between(Head("AndroidSliceShell.Auth.cs"),
            "private List<ComposableNode> SignInForm(", "fields.AddRange("));
        // After it the first screen is shown, which says so too.
        Assert.Contains("if (_accountDeletedNotice && state.Step == StartStep.Open)", Head("AndroidSliceShell.Start.Compose.cs"));
        // Typed passwords never outlive the page.
        Assert.Contains("ClearProfileAccountFields();", Between(Head("AndroidSliceShell.SettingsPages.Compose.cs"),
            "private void ReleaseSettingsProfile()", "\n    }\n"));
    }

    [Theory]
    [InlineData("Valid#Pass1", "Other#Pass1", "Profile_PasswordsDoNotMatch")]
    // A mismatch is named before the policy, as the source does.
    [InlineData("short", "different", "Profile_PasswordsDoNotMatch")]
    [InlineData("short", "short", "PasswordPolicy_Error_Generic")]
    public void ChangePassword_MatchIsCheckedBeforeThePolicy(string replacement, string confirm, string expected) =>
        Assert.Equal(expected, AndroidProfileAccountRules.PasswordError(replacement, confirm));

    [Fact]
    public void ChangePassword_AMatchingPasswordThePolicyAcceptsIsSent()
    {
        var accepted = AcceptedPassword();
        Assert.Null(AndroidProfileAccountRules.PasswordError(accepted, accepted));
        Assert.True(AndroidProfileAccountRules.CanChangePassword("current", accepted, accepted));
        Assert.False(AndroidProfileAccountRules.CanChangePassword(" ", accepted, accepted));
        Assert.False(AndroidProfileAccountRules.CanChangePassword("current", accepted, ""));
        Assert.False(AndroidProfileAccountRules.CanChangePassword("current", "short", "short"));
    }

    [Fact]
    public void DeleteAccount_OutcomeFollowsThePresentersAnswer()
    {
        var signedIn = new NativeAuthState(NativePhase.Ready, NativeDestination.Dashboard, UserId: "owner-a");
        var signedOut = new NativeAuthState(NativePhase.Ready, NativeDestination.SignIn);

        Assert.Equal(new AndroidAccountDeleteOutcome(true, true, null, null),
            AndroidProfileAccountRules.AfterDelete(new(true, signedOut)));
        // Refused: the session stays and Profile names the reason.
        Assert.Equal(new AndroidAccountDeleteOutcome(false, false, "Profile_DeletionFailed", "Profile_DeletionBlocked"),
            AndroidProfileAccountRules.AfterDelete(new(false, signedIn, "Profile_DeletionBlocked")));
        // Refused because the owner changed: the presenter ended the session; Sign In shows it, no error here.
        Assert.Equal(new AndroidAccountDeleteOutcome(true, false, null, null),
            AndroidProfileAccountRules.AfterDelete(new(false, signedOut, "Profile_DeletionBlocked")));
    }

    private static string AcceptedPassword()
    {
        foreach (var candidate in new[] { "Valid#Pass1234", "Abcdef1!", "CorrectHorse9!Battery" })
            if (SentenceStudio.Contracts.Auth.PasswordPolicy.IsSatisfied(candidate))
                return candidate;
        throw new InvalidOperationException("No sample password satisfies the shared policy.");
    }
}
