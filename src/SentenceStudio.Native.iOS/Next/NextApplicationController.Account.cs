using SentenceStudio.Contracts.Auth;

namespace SentenceStudio.Native.iOS.Next;

internal enum NextAccountEntry { SignIn, Register, Recovery }

// Source ApplicationController.Account: Create Account and Forgot Password beside Sign In,
// driven by the shared NativeAuthPresenter (the same registration and recovery calls).
internal sealed partial class NextApplicationController
{
    internal NextAccountEntry AccountEntry { get; private set; } = NextAccountEntry.SignIn;
    internal string? AccountErrorKey { get; private set; }
    internal bool RegistrationComplete { get; private set; }
    internal bool ResetSent { get; private set; }
    internal string RegisterName { get; private set; } = string.Empty;
    internal string RegisterPassword { get; private set; } = string.Empty;
    internal string RegisterConfirm { get; private set; } = string.Empty;
    internal bool ShowRegisterPassword { get; private set; }
    internal bool ShowRegisterConfirm { get; private set; }
    // The password field that has the keyboard, so Show/Hide can close it as the source's field swap does.
    internal string? FocusedSecret { get; private set; }

    internal bool CanRegister => !IsBusy && _auth is not null
        && !string.IsNullOrWhiteSpace(RegisterName) && !string.IsNullOrWhiteSpace(Email)
        && PasswordPolicy.IsSatisfied(RegisterPassword) && RegisterPassword == RegisterConfirm;

    internal bool CanRequestRecovery => !IsBusy && _auth is not null && !string.IsNullOrWhiteSpace(Email);

    internal void OpenSignIn() => OpenAccountEntry(NextAccountEntry.SignIn);
    internal void OpenRegister() => OpenAccountEntry(NextAccountEntry.Register);
    internal void OpenRecovery() => OpenAccountEntry(NextAccountEntry.Recovery);

    private void OpenAccountEntry(NextAccountEntry entry)
    {
        if (IsBusy || Auth.UserId is not null)
            return;
        AccountEntry = entry;
        AccountErrorKey = null;
        // The released macOS LoginPage starts with errorMessage null on each visit (LoginPage.razor:86);
        // released iOS kept the sign-in error across routes. A Blocked error is configuration and stays.
        if (OperatingSystem.IsMacOS() && Auth is { Phase: NativePhase.Error, ErrorKey: not null })
            Auth = Auth with { Phase = NativePhase.Ready, ErrorKey = null };
        RegistrationComplete = false;
        ResetSent = false;
        Password = string.Empty;
        RegisterPassword = string.Empty;
        RegisterConfirm = string.Empty;
        ShowPassword = false;
        ShowRegisterPassword = false;
        ShowRegisterConfirm = false;
        FocusedSecret = null;
        Publish();
    }

    internal void ChangeRegisterName(string value)
    {
        if (IsBusy || RegisterName == value)
            return;
        RegisterName = value;
        Publish();
    }

    internal void ChangeRegisterPassword(string value)
    {
        if (IsBusy || RegisterPassword == value)
            return;
        RegisterPassword = value;
        Publish();
    }

    internal void ChangeRegisterConfirm(string value)
    {
        if (IsBusy || RegisterConfirm == value)
            return;
        RegisterConfirm = value;
        Publish();
    }

    internal void ToggleRegisterPassword()
    {
        if (IsBusy)
            return;
        ShowRegisterPassword = !ShowRegisterPassword;
        ClearSecretFocusOnIOS();
        Publish();
    }

    internal void ToggleRegisterConfirm()
    {
        if (IsBusy)
            return;
        ShowRegisterConfirm = !ShowRegisterConfirm;
        ClearSecretFocusOnIOS();
        Publish();
    }

    internal void ChangeSecretFocus(string id, bool focused)
    {
        var next = focused ? id : FocusedSecret == id ? null : FocusedSecret;
        if (next == FocusedSecret)
            return;
        FocusedSecret = next;
        Publish();
    }

    internal void Register()
    {
        if (!CanRegister || AccountEntry != NextAccountEntry.Register)
            return;
        var email = Email.Trim();
        var password = RegisterPassword;
        var name = RegisterName.Trim();
        AccountErrorKey = null;
        Run(async () =>
        {
            NativeRegistrationResult result;
            try
            {
                result = await _auth!.RegisterAsync(email, password, name, _lifetime.Token);
            }
            finally
            {
                RegisterPassword = string.Empty;
                RegisterConfirm = string.Empty;
            }
            switch (result)
            {
                case { Outcome: NativeRegistrationOutcome.SignedIn, AuthState: { } signedIn }:
                    Auth = signedIn;
                    AccountEntry = NextAccountEntry.SignIn;
                    break;
                case { Outcome: NativeRegistrationOutcome.ConfirmationRequired }:
                    Auth = _auth.State;
                    RegistrationComplete = true;
                    break;
                default:
                    Auth = result.AuthState ?? _auth.State;
                    AccountErrorKey = result.ErrorKey ?? NativeText.UnexpectedError;
                    break;
            }
        });
    }

    internal void RequestRecovery()
    {
        if (!CanRequestRecovery || AccountEntry != NextAccountEntry.Recovery)
            return;
        var email = Email.Trim();
        AccountErrorKey = null;
        Run(async () =>
        {
            var result = await _auth!.RequestPasswordRecoveryAsync(email, _lifetime.Token);
            if (result.Outcome == NativePasswordRecoveryOutcome.Accepted)
                ResetSent = true;
            else
                AccountErrorKey = result.ErrorKey ?? "NativeAuth_RecoveryFailed";
        });
    }
}
