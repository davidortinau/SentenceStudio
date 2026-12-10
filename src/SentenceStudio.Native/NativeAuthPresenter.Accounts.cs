using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Auth;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.Native;

public sealed partial class NativeAuthPresenter
{
    public async Task<NativeRegistrationResult> RegisterAsync(
        string email, string password, string displayName,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (State.UserId is not null || auth.IsSignedIn)
                return new(NativeRegistrationOutcome.Unavailable, "Register_NotAvailable");
            if (string.IsNullOrWhiteSpace(email)
                || string.IsNullOrWhiteSpace(password)
                || string.IsNullOrWhiteSpace(displayName))
                return new(NativeRegistrationOutcome.Rejected, "Register_Failed");
            // Never send a password the shared policy already rejects.
            if (!SentenceStudio.Contracts.Auth.PasswordPolicy.IsSatisfied(password))
                return new(NativeRegistrationOutcome.Rejected,
                    SentenceStudio.Contracts.Auth.PasswordPolicy.GenericServerErrorKey);
            if (!BeginAuthentication())
            {
                var blocked = RefuseChangedOwner();
                return new(NativeRegistrationOutcome.Failed,
                    NativeText.InvalidCredentials, blocked);
            }

            using var authentication = await scope.EnterAuthenticationAsync(cancellationToken);
            if (_transition is not { } transition || !scope.IsCurrent(transition))
            {
                var blocked = RefuseChangedOwner();
                return new(NativeRegistrationOutcome.Failed,
                    NativeText.InvalidCredentials, blocked);
            }
            SetState(new(NativePhase.Loading, NativeDestination.SignIn));
            var response = await auth.RegisterWithOutcomeAsync(
                email.Trim(), password, displayName.Trim(), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!scope.IsCurrent(transition))
            {
                var blocked = RefuseChangedOwner();
                return new(NativeRegistrationOutcome.Failed,
                    NativeText.InvalidCredentials, blocked);
            }

            if (response.Outcome == AuthRegistrationOutcome.SignedIn)
            {
                if (response.Session is null)
                {
                    var missing = SetState(new(NativePhase.Error, NativeDestination.SignIn,
                        ErrorKey: NativeText.UnexpectedError));
                    return new(NativeRegistrationOutcome.Failed,
                        NativeText.UnexpectedError, missing);
                }
                var state = await EnterAuthenticatedAsync(
                    response.Session, cancellationToken);
                // Source RegisterPage always continues to /onboarding: the API
                // seeds default languages, so the post-login router alone would
                // skip the first-run journey for a brand-new account.
                if (state is { Phase: NativePhase.Ready,
                        Destination: NativeDestination.Dashboard, UserId: not null })
                {
                    SetOnboardingPending(state.UserId, true);
                    state = SetState(state with { Destination = NativeDestination.Onboarding });
                }
                return state.Phase is NativePhase.Ready or NativePhase.PendingSync
                    && state.UserId is not null
                    ? new(NativeRegistrationOutcome.SignedIn, AuthState: state)
                    : new(NativeRegistrationOutcome.Failed,
                        state.ErrorKey ?? NativeText.UnexpectedError, state);
            }

            SetState(new(NativePhase.Ready, NativeDestination.SignIn));
            return response.Outcome switch
            {
                AuthRegistrationOutcome.ConfirmationRequired =>
                    new(NativeRegistrationOutcome.ConfirmationRequired,
                        "NativeAuth_RegistrationAccepted"),
                AuthRegistrationOutcome.TransportFailure =>
                    new(NativeRegistrationOutcome.TransportFailure,
                        NativeText.ConnectionError),
                AuthRegistrationOutcome.Unavailable =>
                    new(NativeRegistrationOutcome.Unavailable,
                        "Register_NotAvailable"),
                _ => new(NativeRegistrationOutcome.Rejected,
                    SentenceStudio.Contracts.Auth.PasswordPolicy.ServerErrorKeyFor(
                        response.ErrorCodes) ?? "Register_Failed")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (_state is { Phase: NativePhase.Loading, UserId: null })
                SetState(new(NativePhase.Ready, NativeDestination.SignIn));
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Native registration did not complete ({FailureType}).",
                ex.GetType().Name);
            var failed = SetState(new(NativePhase.Error, NativeDestination.SignIn,
                ErrorKey: NativeText.UnexpectedError));
            return new(NativeRegistrationOutcome.Failed,
                NativeText.UnexpectedError, failed);
        }
        finally
        {
            if (State.UserId is null
                || State.Phase is not (NativePhase.Ready or NativePhase.PendingSync))
                ClearOwnedScope();
            _gate.Release();
        }
    }

    public async Task<NativePasswordRecoveryResult> RequestPasswordRecoveryAsync(
        string email, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (State.UserId is not null || auth.IsSignedIn)
                return new(NativePasswordRecoveryOutcome.Unavailable,
                    "NativeAuth_RecoveryUnavailable");
            if (string.IsNullOrWhiteSpace(email))
                return new(NativePasswordRecoveryOutcome.Rejected,
                    "NativeAuth_RecoveryFailed");

            var response = await auth.RequestPasswordRecoveryAsync(
                email.Trim(), cancellationToken);
            return response.Outcome switch
            {
                AuthPasswordRecoveryOutcome.Accepted =>
                    new(NativePasswordRecoveryOutcome.Accepted,
                        "ForgotPassword_ResetSent"),
                AuthPasswordRecoveryOutcome.TransportFailure =>
                    new(NativePasswordRecoveryOutcome.TransportFailure,
                        NativeText.ConnectionError),
                AuthPasswordRecoveryOutcome.Unavailable =>
                    new(NativePasswordRecoveryOutcome.Unavailable,
                        "NativeAuth_RecoveryUnavailable"),
                _ => new(NativePasswordRecoveryOutcome.Rejected,
                    "NativeAuth_RecoveryFailed")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Native password recovery did not complete ({FailureType}).",
                ex.GetType().Name);
            return new(NativePasswordRecoveryOutcome.Rejected,
                "NativeAuth_RecoveryFailed");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Changes the signed-in owner's password. The request goes only for the trusted owner
    /// whose token is current; any other state returns false without a state change.
    /// </summary>
    public async Task<bool> ChangePasswordAsync(
        string currentPassword, string newPassword,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(currentPassword)
            || !SentenceStudio.Contracts.Auth.PasswordPolicy.IsSatisfied(newPassword))
            return false;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (await CheckSignedInOwnerAsync() != OwnerCheck.Trusted)
                return false;
            cancellationToken.ThrowIfCancellationRequested();
            return await auth.ChangePasswordAsync(currentPassword, newPassword);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Native password change did not complete ({FailureType}).",
                ex.GetType().Name);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Deletes the signed-in owner's account. The auth service signs out after the server
    /// deletes the account, so the presenter owns the transition to Sign In here; a refused
    /// request keeps the session and the owner scope.
    /// </summary>
    public async Task<NativeAccountDeletionResult> DeleteAccountAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            using var authentication = await scope.EnterAuthenticationAsync(cancellationToken);
            switch (await CheckSignedInOwnerAsync())
            {
                case OwnerCheck.Changed:
                    return new(false, RefuseChangedOwner());
                case OwnerCheck.NoToken:
                    return new(false, State);
            }
            cancellationToken.ThrowIfCancellationRequested();
            var outcome = await auth.DeleteAccountWithOutcomeAsync();
            if (!outcome.Deleted)
                return new(false, State, DeletionDetailKey(outcome.Detail));

            // The server account is gone: the device keeps no session or owner for it.
            if (auth.IsSignedIn)
                await auth.SignOutAsync();
            ClearOwnedScope();
            _trustedOwnerId = null;
            return new(true, SetState(new(NativePhase.Ready, NativeDestination.SignIn)));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Native account deletion did not complete ({FailureType}).",
                ex.GetType().Name);
            return new(false, State);
        }
        finally
        {
            _gate.Release();
        }
    }

    // The server's detail is English only; an unknown one falls back to the generic text.
    internal static string? DeletionDetailKey(string? detail) => detail switch
    {
        AccountDeletionProblem.PartlyRemoved => "Profile_DeletionPartlyRemoved",
        AccountDeletionProblem.NothingRemoved => "Profile_DeletionNothingRemoved",
        _ => null,
    };

    private enum OwnerCheck { Trusted, Changed, NoToken }

    private async Task<OwnerCheck> CheckSignedInOwnerAsync()
    {
        if (_trustedOwnerId is not { } owner
            || State is not { Phase: NativePhase.Ready or NativePhase.PendingSync, UserId: { } current }
            || !string.Equals(current, owner, StringComparison.Ordinal)
            || !string.Equals(preferences.Get(UserProfileRepository.ActiveProfileIdKey, string.Empty),
                owner, StringComparison.Ordinal)
            || _published is { } published && !scope.IsCurrent(published))
            return OwnerCheck.Changed;
        var claim = ParseOwnerClaim(await auth.GetAccessTokenAsync([]));
        if (claim is null)
            return OwnerCheck.NoToken;
        return string.Equals(claim, owner, StringComparison.Ordinal)
            ? OwnerCheck.Trusted : OwnerCheck.Changed;
    }
}
