using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Auth;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.App;

internal enum AccountEntryPage { SignIn, Register, Recovery }

// The start's account step: create an account, sign in, or ask for a new password.
internal sealed partial class AppController
{
    internal AccountEntryPage AccountEntry { get; private set; } = AccountEntryPage.Register;
    internal string? AccountErrorKey { get; private set; }
    internal bool RegistrationComplete { get; private set; }
    internal bool ResetSent { get; private set; }
    internal string RegisterPassword { get; private set; } = string.Empty;
    internal string RegisterConfirm { get; private set; } = string.Empty;
    internal bool ShowRegisterPassword { get; private set; }
    internal bool ShowRegisterConfirm { get; private set; }
    // The password field that has the keyboard, so Show/Hide can close it as the source's field swap does.
    internal string? FocusedSecret { get; private set; }

    internal bool CanRegister => !IsBusy && _auth is not null && _start is not null
        && !string.IsNullOrWhiteSpace(Email)
        && PasswordPolicy.IsSatisfied(RegisterPassword) && RegisterPassword == RegisterConfirm;

    /// <summary>What went wrong on the form that is open, also outside the request it makes.</summary>
    internal string? AccountFormErrorKey => AccountErrorKey ?? (StartRules.HasSignInError(Auth) ? Auth.ErrorKey : null);

    /// <summary>A new account is refused while a session is still held, so it is not offered then.</summary>
    internal bool OffersRegister => !IsBusy && _services?.Provider.GetService<IAuthService>()?.IsSignedIn != true;

    internal bool CanRequestRecovery => !IsBusy && _auth is not null && !string.IsNullOrWhiteSpace(Email);

    internal void OpenSignIn() => OpenAccountEntry(AccountEntryPage.SignIn);
    internal void OpenRegister() => OpenAccountEntry(AccountEntryPage.Register);
    internal void OpenRecovery() => OpenAccountEntry(AccountEntryPage.Recovery);

    private void OpenAccountEntry(AccountEntryPage entry)
    {
        if (IsBusy || Auth.UserId is not null)
            return;
        ClearAccountEntry(entry);
        ClearSignInError();
        Publish();
    }

    // A form that is opened again says nothing of the last try. What blocks every sign-in stays.
    private void ClearSignInError()
    {
        if (_auth is not null && StartRules.HasSignInError(Auth))
            Auth = _isSessionHeld ? Auth with { Phase = NativePhase.PendingSync, ErrorKey = NativeText.ConnectionError }
                : Auth with { Phase = NativePhase.Ready, ErrorKey = null };
    }

    private void ClearAccountEntry(AccountEntryPage entry)
    {
        AccountEntry = entry;
        AccountErrorKey = null;
        RegistrationComplete = false;
        ResetSent = false;
        Password = string.Empty;
        RegisterPassword = string.Empty;
        RegisterConfirm = string.Empty;
        ShowPassword = false;
        ShowRegisterPassword = false;
        ShowRegisterConfirm = false;
        FocusedSecret = null;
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
        FocusedSecret = null;
        Publish();
    }

    internal void ToggleRegisterConfirm()
    {
        if (IsBusy)
            return;
        ShowRegisterConfirm = !ShowRegisterConfirm;
        FocusedSecret = null;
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
        if (!CanRegister || AccountEntry != AccountEntryPage.Register)
            return;
        var email = Email.Trim();
        var password = RegisterPassword;
        // The start asks for no name; Profile has it.
        var name = StartDefaults.NameFor(null, email);
        AccountErrorKey = null;
        Run(async () =>
        {
            await _start!.RegisteringAsync(email, _lifetime.Token);
            var result = await _auth!.RegisterAsync(email, password, name, _lifetime.Token);
            // One that could not be sent is there to be sent again.
            if (result.Outcome is not (NativeRegistrationOutcome.TransportFailure or NativeRegistrationOutcome.Unavailable))
                (RegisterPassword, RegisterConfirm) = (string.Empty, string.Empty);
            switch (result)
            {
                case { Outcome: NativeRegistrationOutcome.SignedIn, AuthState: { } signedIn }:
                    Auth = signedIn;
                    break;
                case { Outcome: NativeRegistrationOutcome.ConfirmationRequired }:
                    Auth = _auth.State;
                    RegistrationComplete = true;
                    break;
                default:
                    Auth = result.AuthState ?? _auth.State;
                    AccountErrorKey = result.ErrorKey ?? NativeText.UnexpectedError;
                    await _start.NotRegisteredAsync(_lifetime.Token);
                    break;
            }
        });
    }

    internal void RequestRecovery()
    {
        if (!CanRequestRecovery || AccountEntry != AccountEntryPage.Recovery)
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
