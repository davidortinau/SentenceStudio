using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

public sealed partial class NativeAuthPresenter
{
    public async Task<NativeOnboardingResult> SaveOnboardingProfileAsync(
        NativeOnboardingDraft draft, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (draft is null || string.IsNullOrWhiteSpace(draft.Name)
                || !NativeOnboardingOptions.NativeLanguages.Contains(draft.NativeLanguage)
                || !NativeOnboardingOptions.TargetLanguages.Contains(draft.TargetLanguage)
                || !NativeOnboardingOptions.SessionMinutes.Contains(draft.PreferredSessionMinutes)
                || !NativeOnboardingOptions.CefrLevels.Contains(draft.TargetCefrLevel))
                return new(NativeOnboardingOutcome.Invalid,
                    "NativeOnboarding_Incomplete");
            if (!TryOnboardingOwner(out var owner)
                || !await HasPublishedTokenOwnerAsync(owner, cancellationToken))
                return new(NativeOnboardingOutcome.Blocked,
                    NativeText.InvalidCredentials);

            // Set up on another device since this began: what was chosen there stands.
            if (start is not null)
            {
                if (await sync.SynchronizeAsync(owner, cancellationToken) != NativeSyncOutcome.Confirmed)
                    return new(NativeOnboardingOutcome.Failed, NativeText.ConnectionError);
                if (await IsSetUpElsewhereAsync(owner, cancellationToken))
                    return new(NativeOnboardingOutcome.Success, ContentStepsDone: 1);
            }

            RememberOnboardingAnswer(owner, draft);

            // Native profile sync is download-only: the server must accept the
            // choice first or the next profile download would silently revert it.
            var remote = profileRemote is null
                ? NativeProfileRemoteOutcome.Unavailable
                : await profileRemote.SaveOnboardingAsync(owner, draft, cancellationToken);
            if (remote != NativeProfileRemoteOutcome.Saved)
            {
                logger.LogWarning("Native onboarding profile was not accepted remotely ({Outcome}).",
                    remote);
                return new(NativeOnboardingOutcome.Failed,
                    remote == NativeProfileRemoteOutcome.TransportFailure
                        ? NativeText.ConnectionError : "NativeOnboarding_SaveFailed");
            }
            if (!TryOnboardingOwner(out var remoteOwner) || remoteOwner != owner)
                return new(NativeOnboardingOutcome.Blocked,
                    NativeText.InvalidCredentials);

            var writes = profileWrites ?? profiles as SentenceStudio.Data.Stores.IUserProfileWriteStore
                ?? throw new NotSupportedException("The profile store has no onboarding write.");
            var changed = await writes.SaveOnboardingProfileForOwnerAsync(
                owner, draft.Name, draft.NativeLanguage, draft.TargetLanguage,
                draft.PreferredSessionMinutes, draft.TargetCefrLevel, auth.UserName,
                cancellationToken);
            if (changed > 0)
                pendingWrites.MarkPending(owner);
            if (!TryOnboardingOwner(out var currentOwner) || currentOwner != owner)
                return new(NativeOnboardingOutcome.Blocked,
                    NativeText.InvalidCredentials);
            return changed >= 0
                ? new(NativeOnboardingOutcome.Success, ContentStepsDone: 1)
                : new(NativeOnboardingOutcome.Failed,
                    "NativeOnboarding_SaveFailed");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Native onboarding profile could not be saved.");
            return new(NativeOnboardingOutcome.Failed,
                "NativeOnboarding_SaveFailed");
        }
        finally
        {
            _gate.Release();
        }
    }

    // Keys of every answer sent for an owner. An answer that got lost may still have arrived, and what it set is the
    // learner's own: the profile then holds one of these.
    private static string OnboardingSentKey(string owner) => $"onboarding_sent:{owner}";

    internal static string OnboardingAnswer(string? name, string? native, string? target, int minutes, string? level) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            string.Join('\u001f', name?.Trim(), native, target, minutes, level))), 0, 8);

    private void RememberOnboardingAnswer(string owner, NativeOnboardingDraft draft)
    {
        var sent = preferences.Get(OnboardingSentKey(owner), string.Empty);
        var answer = OnboardingAnswer(draft.Name, draft.NativeLanguage, draft.TargetLanguage, draft.PreferredSessionMinutes, draft.TargetCefrLevel);
        if (!sent.Contains(answer, StringComparison.Ordinal))
            preferences.Set(OnboardingSentKey(owner), sent + answer + ",");
    }

    // Set before the starter words are made, so a second try finishes what the first began.
    private static string OnboardingStarterKey(string owner) => $"onboarding_starter:{owner}";

    private void ForgetOnboarding(string owner)
    {
        preferences.Remove(OnboardingSentKey(owner));
        preferences.Remove(OnboardingStarterKey(owner));
    }

    /// <summary>
    /// Whether the account holds what this device's onboarding made and nothing else. A profile that is still as it was
    /// answered here says little: the account may have been used elsewhere for weeks.
    /// </summary>
    private async Task<bool> IsOwnOnboardingAsync(
        string owner, SentenceStudio.Services.Starting.StartAccount account, CancellationToken cancellationToken) =>
        !account.Finished && (account.Traces & ~(SentenceStudio.Services.Starting.StartTrace.Level
            | (preferences.Get(OnboardingStarterKey(owner), false) ? SentenceStudio.Services.Starting.StartTrace.Starter
                : SentenceStudio.Services.Starting.StartTrace.None))) == 0
        && preferences.Get(OnboardingSentKey(owner), string.Empty) is { Length: > 0 } sent
        && await profiles.GetByIdAsync(owner, cancellationToken) is { } profile
        && sent.Contains(OnboardingAnswer(profile.Name, profile.NativeLanguage, profile.TargetLanguage,
            profile.PreferredSessionMinutes, profile.TargetCEFRLevel), StringComparison.Ordinal);

    private async Task<bool> IsSetUpElsewhereAsync(string owner, CancellationToken cancellationToken) =>
        await start!.LookAsync(owner, [], cancellationToken) is { IsTouched: true, LacksLanguage: false } account
        && !await IsOwnOnboardingAsync(owner, account, cancellationToken);

    public async Task<NativeOnboardingResult> FinishOnboardingAsync(
        bool createStarter, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!TryOnboardingOwner(out var owner)
                || !await HasPublishedTokenOwnerAsync(owner, cancellationToken))
                return new(NativeOnboardingOutcome.Blocked,
                    NativeText.InvalidCredentials);
            var profile = await profiles.GetByIdAsync(owner, cancellationToken);
            if (!TryOnboardingOwner(out var currentOwner) || currentOwner != owner)
                return new(NativeOnboardingOutcome.Blocked,
                    NativeText.InvalidCredentials);
            if (profile is null || string.IsNullOrWhiteSpace(profile.Name)
                || string.IsNullOrWhiteSpace(profile.NativeLanguage)
                || string.IsNullOrWhiteSpace(profile.TargetLanguage))
                return new(NativeOnboardingOutcome.Invalid,
                    "NativeOnboarding_Incomplete");

            var steps = 1;
            if (createStarter && (start is null || !await IsSetUpElsewhereAsync(owner, cancellationToken)))
            {
                preferences.Set(OnboardingStarterKey(owner), true);
                var starter = await resources.CreateStarterAsync(cancellationToken);
                if (starter.Result is not (NativeResourceMutationResult.Success
                    or NativeResourceMutationResult.AlreadyPresent))
                    return new(NativeOnboardingOutcome.Failed,
                        starter.ErrorKey ?? "NativeOnboarding_StarterFailed", steps);
                if (!TryOnboardingOwner(out currentOwner) || currentOwner != owner)
                    return new(NativeOnboardingOutcome.Blocked,
                        NativeText.InvalidCredentials, steps);
                steps++;
                var ownedSkills = await skills.ListAsync(owner);
                if (!TryOnboardingOwner(out currentOwner) || currentOwner != owner)
                    return new(NativeOnboardingOutcome.Blocked,
                        NativeText.InvalidCredentials, steps);
                if (ownedSkills.Count == 0)
                {
                    var skillId = await skills.SaveAsync(new SkillProfile {
                        Title = $"Beginner {profile.TargetLanguage}",
                        Language = profile.TargetLanguage
                    }, owner, triggerSync: false);
                    if (string.IsNullOrWhiteSpace(skillId))
                        return new(NativeOnboardingOutcome.Failed,
                            "NativeOnboarding_StarterFailed", steps);
                    pendingWrites.MarkPending(owner);
                }
                steps++;
            }

            if (!await HasPublishedTokenOwnerAsync(owner, cancellationToken)
                || !TryOnboardingOwner(out currentOwner) || currentOwner != owner)
                return new(NativeOnboardingOutcome.Blocked,
                    NativeText.InvalidCredentials, steps);
            preferences.Set("is_onboarded", true);
            SetOnboardingPending(owner, false);
            ForgetOnboarding(owner);
            // Onboarding chose the language being studied.
            await studySettings.ApplyLoggedAsync(owner, logger, cancellationToken);
            SetState(new(NativePhase.Ready, NativeDestination.Dashboard, owner,
                HasPendingSync: pendingWrites.IsPending(owner)));
            return new(NativeOnboardingOutcome.Success, ContentStepsDone: steps);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Native onboarding completion failed.");
            return new(NativeOnboardingOutcome.Failed,
                "NativeOnboarding_StarterFailed");
        }
        finally
        {
            _gate.Release();
        }
    }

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
            ForgetOnboarding(owner);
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
    /// Source Onboarding.razor LoadSuggestedNames: after the target language step,
    /// eight names for that language. Only the onboarding owner may ask, and a
    /// result that arrives after the owner changed is dropped (empty).
    /// </summary>
    public async Task<ImmutableArray<string>> SuggestOnboardingNamesAsync(
        string targetLanguage, CancellationToken cancellationToken = default)
    {
        if (onboardingNames is null
            || !NativeOnboardingOptions.TargetLanguages.Contains(targetLanguage)
            || !TryOnboardingOwner(out var owner))
            return [];
        var names = await onboardingNames.SuggestAsync(owner, targetLanguage, cancellationToken);
        return TryOnboardingOwner(out var current) && current == owner && !names.IsDefault
            ? names : [];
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

    private bool TryOnboardingOwner(out string owner)
    {
        if (State is {
                Phase: NativePhase.Ready,
                Destination: NativeDestination.Onboarding,
                UserId: { } scopedOwner }
            && _published is { } published && scope.IsCurrent(published)
            && scope.TryGetUserProfileId(out var active)
            && string.Equals(active, scopedOwner, StringComparison.Ordinal)
            && string.Equals(
                preferences.Get(ActiveProfile.PreferenceKey, string.Empty),
                scopedOwner, StringComparison.Ordinal))
        {
            owner = scopedOwner;
            return true;
        }
        owner = string.Empty;
        return false;
    }
}
