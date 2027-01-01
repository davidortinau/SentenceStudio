using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.Native;

public sealed partial class NativeAuthPresenter
{
    /// <summary>
    /// The start is done (<see cref="SentenceStudio.Services.Starting.StartStep.Done"/>): the signed-in owner goes to
    /// Study, with the language and the minutes it saved. False when the owner is no longer the one signed in, and also, with
    /// <see cref="State"/> still theirs, when their token could not be renewed just now: ask again when the learner does,
    /// not by itself.
    /// </summary>
    public async Task<bool> CompleteStartAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (State is not { Phase: NativePhase.Ready, UserId: { } owner }
                || !await HasPublishedTokenOwnerAsync(owner, cancellationToken))
                return false;
            preferences.Set("is_onboarded", true);
            SetOnboardingPending(owner, false);
            await studySettings.ApplyLoggedAsync(owner, logger, cancellationToken);
            SetState(new(NativePhase.Ready, NativeDestination.Dashboard, owner, HasPendingSync: pendingWrites.IsPending(owner)));
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Source Index.razor CreateStarterResourceAsync: a learner on the Dashboard
    /// whose profile has no target language is sent to onboarding instead of
    /// being told to set one. Only the published owner's own profile is read;
    /// the per-owner pending marker resumes onboarding after a restart. Returns
    /// false, and changes nothing, when the owner is not current, the owner's
    /// profile is not on this device, or the profile already has a target language.
    /// </summary>
    public async Task<bool> BeginOnboardingForMissingTargetLanguageAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (State is not {
                    Phase: NativePhase.Ready,
                    Destination: NativeDestination.Dashboard,
                    UserId: { } owner } current
                || !await HasPublishedTokenOwnerAsync(owner, cancellationToken))
                return false;
            // No local profile is not "no target language": onboarding would then
            // save over the server's profile, so the route fails closed.
            var profile = await profiles.GetByIdAsync(owner, cancellationToken);
            if (profile is null)
            {
                logger.LogWarning("Native onboarding route refused: the owner's profile is not on this device.");
                return false;
            }
            if (!string.IsNullOrWhiteSpace(profile.TargetLanguage)
                || State is not { Phase: NativePhase.Ready,
                    Destination: NativeDestination.Dashboard, UserId: { } stillOwner }
                || stillOwner != owner
                || !await HasPublishedTokenOwnerAsync(owner, cancellationToken))
                return false;
            logger.LogInformation("Native Dashboard routed a learner with no target language to onboarding.");
            SetOnboardingPending(owner, true);
            SetState(new(NativePhase.Ready, NativeDestination.Onboarding, owner,
                HasPendingSync: current.HasPendingSync || pendingWrites.IsPending(owner)));
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }
}
